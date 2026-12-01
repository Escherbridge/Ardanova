namespace ArdaNova.Application.Tests.Flows;

using System.Net;
using System.Text;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Mappings;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure;
using ArdaNova.Infrastructure.Azoa;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Outbox;
using ArdaNova.Infrastructure.Repositories;
using ArdaNova.Infrastructure.UnitOfWork;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using Npgsql.NameTranslation;

/// <summary>
/// The sale-back value-key guard: a sale is stamped with the key it is sent under, and a different key can neither send,
/// read nor cancel it, so a NOT_FOUND from the wrong key is never believed and units never come back for a sale the node ran.
/// Real PayoutService, guard, token balances, parked-sale worker and Postgres; only the node's HTTP edge is faked, and it
/// scopes receipts to the admitting key as the real node does. See Implementations/AGENTS.md §Sale-back value key.
/// </summary>
/// <remarks>Needs <c>ARDANOVA_TEST_POSTGRES</c>; without it every database test reports SKIPPED via <see cref="PostgresFactAttribute"/>.</remarks>
[Trait("Category", "Database")]
public sealed class PayoutKeyStampFlowTests : IAsyncLifetime
{
    private const string OldKey = "sale-value-key-aaaaaaaaaaaaaaaaaaaaaaaa";
    private const string NewKey = "sale-value-key-bbbbbbbbbbbbbbbbbbbbbbbb";
    private const string UserId = "seller";
    private const string ConfigId = "config";
    private const int UnitsSold = 3;
    private const int UnitsHeld = 10;

    private static readonly string OldFingerprint = AzoaValueKeyFingerprint.Of(OldKey);
    private static readonly string NewFingerprint = AzoaValueKeyFingerprint.Of(NewKey);
    private static readonly Guid AvatarId = Guid.Parse("6f1d7c1e-2c55-4c2a-9a5e-0f6f2b1d3a22");

    private readonly FakeNode _node = new();
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_payoutkey_" + Guid.NewGuid().ToString("N")[..12],
        };
        var enums = typeof(PayoutStatus).Assembly.GetTypes()
            .Where(type => type.IsEnum && type.Namespace == "ArdaNova.Domain.Models.Enums").ToList();
        var translator = new NpgsqlNullNameTranslator();
        var builder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var type in enums)
            builder.MapEnum(type, type.Name, translator);
        _dataSource = builder.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>()
            .UseNpgsql(_dataSource, npgsql =>
            {
                foreach (var type in enums)
                    npgsql.MapEnum(type, type.Name, "public", translator);
            })
            // One throwaway database per test, by design; EF's "many service providers" heuristic is a false positive here.
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options;

        await using var db = NewContext();
        await db.Database.EnsureCreatedAsync();
        var now = DateTime.UtcNow;
        db.Users.Add(new User { id = UserId, email = "seller@example.test", createdAt = now, updatedAt = now });
        db.Projects.Add(new Project { id = "project", slug = "sale-project", title = "Sale project", createdById = UserId, createdAt = now, updatedAt = now });
        db.ProjectTokenConfigs.Add(new ProjectTokenConfig
        {
            id = ConfigId, projectId = "project", unitName = "Units", gateStatus = ProjectGateStatus.ACTIVE,
            status = ProjectTokenStatus.ACTIVE, totalSupply = 10000, fundingGoal = 50000, fundingRaised = 60000,
            assetId = "asset-1", assetChain = "Algorand", assetScale = 0, treasuryAddress = "TREASURY",
            treasuryReference = "treasury-1", partitionsDeclaredAt = now, createdAt = now, updatedAt = now,
        });
        db.TokenBalances.Add(new TokenBalance
        {
            id = "balance", userId = UserId, projectTokenConfigId = ConfigId, holderClass = TokenHolderClass.CONTRIBUTOR,
            balance = UnitsHeld, lockedBalance = 0, isLiquid = true, updatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_options is null)
            return;

        await using (var db = NewContext())
            await db.Database.EnsureDeletedAsync();
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
    }

    // --- Flows -------------------------------------------------------------------------------

    [PostgresFact]
    public async Task ASaleIsStampedAtAdmissionThenCompletedUnderTheSameKey()
    {
        var accepted = await AcceptQuoteAsync(OldKey);

        accepted.IsSuccess.Should().BeTrue();
        var sale = await SaleAsync();
        sale.status.Should().Be(PayoutStatus.COMPLETED);
        sale.valueKeyFingerprint.Should().Be(OldFingerprint, "the sale is stamped with the key it is sent under");
        sale.sendStartedAt.Should().NotBeNull("the send phase is recorded before the outbound call");
        (await BalanceAsync()).Should().Be((UnitsHeld - UnitsSold, 0L), "the sold units were debited once");
        _node.Exchanges.Should().ContainSingle();
        (await BlockedAsync(OldKey)).Total.Should().Be(0);
    }

    [PostgresFact]
    public async Task AKeyChangedAfterTheSend_TheWorkerMakesNoNodeCall_ReturnsNoUnits_AndTheRowIsHeldAndCounted()
    {
        await ParkUnderOldKeyAsync();
        var requestsBefore = _node.Requests.Count;

        var outcome = await RunWorkerAsync(NewKey);

        outcome.Settled.Should().Be(0);
        _node.Requests.Count.Should().Be(requestsBefore, "a row stamped under another key is neither sent nor read");
        var sale = await SaleAsync();
        (sale.status, sale.valueKeyFingerprint).Should().Be((PayoutStatus.PROCESSING, OldFingerprint));
        (await BalanceAsync()).Should().Be((UnitsHeld, (long)UnitsSold), "units stay locked: the node ran this sale under the old key");
        (await BlockedAsync(NewKey)).Should().Be(new ValueKeyBlockedRows(1, 0));
        var refusal = await ProcessAsync(NewKey);
        refusal.Code.Should().Be(EconomicSettlementFailureCodes.ValueKeyMismatch);
    }

    [PostgresFact]
    public async Task WhenTheStampedKeyIsRestored_TheHeldSaleCompletesAndTheUnitsAreDebited()
    {
        await ParkUnderOldKeyAsync();
        (await RunWorkerAsync(NewKey)).Settled.Should().Be(0);

        var outcome = await RunWorkerAsync(OldKey);

        outcome.Settled.Should().Be(1);
        (await SaleAsync()).status.Should().Be(PayoutStatus.COMPLETED);
        (await BalanceAsync()).Should().Be((UnitsHeld - UnitsSold, 0L));
        (await BlockedAsync(OldKey)).Total.Should().Be(0);
    }

    [PostgresFact]
    public async Task AnAttemptedRowWithNoStampIsBlockedAsUnprovenUnderAnyKey()
    {
        await SeedLegacyParkedSaleAsync();

        foreach (var runningKey in new[] { OldKey, NewKey })
        {
            (await RunWorkerAsync(runningKey)).Settled.Should().Be(0);
            (await ProcessAsync(runningKey)).Code.Should().Be(EconomicSettlementFailureCodes.ValueKeyUnproven);
            (await BlockedAsync(runningKey)).Should().Be(new ValueKeyBlockedRows(0, 1));
        }

        _node.Requests.Should().BeEmpty("no key can be shown to have sent this row, so nothing is read");
        (await SaleAsync("legacy")).valueKeyFingerprint.Should().BeNull("a restart or rotation never adopts an unproven row");
        (await BalanceAsync()).Should().Be((UnitsHeld, (long)UnitsSold));
    }

    [PostgresFact]
    public async Task CancellingUnderADifferentKeyIsRefused_AndNothingIsReturned()
    {
        await ParkUnderOldKeyAsync();
        var requestsBefore = _node.Requests.Count;

        var cancelled = await NewServiceAndRunAsync(NewKey, service => service.CancelPayoutAsync(_parkedId));

        cancelled.IsFailure.Should().BeTrue();
        cancelled.Code.Should().Be(EconomicSettlementFailureCodes.ValueKeyMismatch);
        _node.Requests.Count.Should().Be(requestsBefore);
        (await SaleAsync()).status.Should().Be(PayoutStatus.PROCESSING);
        (await BalanceAsync()).Should().Be((UnitsHeld, (long)UnitsSold));
    }

    [PostgresFact]
    public async Task ANeverAttemptedRowTakesTheRunningKeyAtItsFirstSend()
    {
        await SeedPendingNeverSentSaleAsync();

        var sold = await NewServiceAndRunAsync(NewKey, service => service.RequestPayoutAsync(UserId, SaleRequest()));

        sold.IsSuccess.Should().BeTrue();
        var sale = await SaleAsync("pending");
        sale.valueKeyFingerprint.Should().Be(NewFingerprint);
        sale.sendStartedAt.Should().NotBeNull();
        sale.status.Should().Be(PayoutStatus.COMPLETED);
        _node.Exchanges.Should().ContainSingle().Which.Key.Should().Be(NewKey);
    }

    [PostgresFact]
    public async Task TheLegacyRequestPathResumingAStampedSaleUnderAnotherKeyIsRefusedBeforeAnySend()
    {
        _node.OnExchange = FakeNode.Behaviour.Unavailable;
        var first = await NewServiceAndRunAsync(OldKey, service => service.RequestPayoutAsync(UserId, SaleRequest()));
        first.IsFailure.Should().BeTrue("the node never answered, so the sale is parked");
        var requestsBefore = _node.Requests.Count;

        var retried = await NewServiceAndRunAsync(NewKey, service => service.RequestPayoutAsync(UserId, SaleRequest()));

        retried.Code.Should().Be(EconomicSettlementFailureCodes.ValueKeyMismatch);
        _node.Requests.Count.Should().Be(requestsBefore, "the resumed send is refused before it reaches the node");
        await using var db = NewContext();
        (await db.PayoutRequests.CountAsync()).Should().Be(1, "a retry resumes the one sale, never starts a second");
        (await BalanceAsync()).Should().Be((UnitsHeld, (long)UnitsSold));
    }

    [PostgresFact]
    public async Task BlockedSalesDoNotStarveAHealthySaleInTheWorkersBatch_AndResumeWhenTheirKeyIsRestored()
    {
        const int batch = 2;
        var old = DateTime.UtcNow.AddHours(-2);
        await using (var db = NewContext())
        {
            for (var i = 0; i < batch + 1; i++)
                db.PayoutRequests.Add(Parked("blocked-" + i, OldFingerprint, old.AddMinutes(i)));
            db.PayoutRequests.Add(Parked("healthy", NewFingerprint, DateTime.UtcNow.AddHours(-1)));
            await db.SaveChangesAsync();
            await db.TokenBalances.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.lockedBalance, (long)(batch + 2)));
        }

        _node.SeedExecuted(new[] { "ardanova:unit-sale:healthy" }, NewKey);
        await using (var db = NewContext())
        {
            var first = await ParkedPayoutReconcilerService.ReconcileOnceAsync(
                new Repository<PayoutRequest>(db), NewService(db, NewKey),
                new ParkedPayoutReconcilerOptions { MinimumAge = TimeSpan.Zero, BatchSize = batch }, DateTimeOffset.UtcNow,
                NullLogger.Instance, CancellationToken.None, NewFingerprint);
            first.Examined.Should().Be(1, "rows the running key cannot serve take no batch slot");
        }

        (await SaleAsync("healthy")).status.Should().Be(PayoutStatus.COMPLETED, "the healthy sale settles in the first cycle");
        (await BlockedAsync(NewKey)).Should().Be(new ValueKeyBlockedRows(batch + 1, 0), "blocked rows stay held and counted");

        _node.SeedExecuted(Enumerable.Range(0, batch + 1).Select(i => "ardanova:unit-sale:blocked-" + i), OldKey);
        await using var restored = NewContext();
        await ParkedPayoutReconcilerService.ReconcileOnceAsync(
            new Repository<PayoutRequest>(restored), NewService(restored, OldKey),
            new ParkedPayoutReconcilerOptions { MinimumAge = TimeSpan.Zero, BatchSize = batch + 1 }, DateTimeOffset.UtcNow,
            NullLogger.Instance, CancellationToken.None, OldFingerprint);
        await using var check = NewContext();
        (await check.PayoutRequests.CountAsync(p => p.id.StartsWith("blocked-") && p.status == PayoutStatus.COMPLETED)).Should().Be(batch + 1);
    }

    [PostgresFact]
    public void TheRealContainerComposesThePayoutServiceWithItsSaleStore_SoNoFullRowWriteRunsFromAStaleEntity()
    {
        var configuration = new ConfigurationManager
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=ardanova_di_test;Username=postgres;Password=not-used",
            ["Azoa:ValueApiKey"] = OldKey,
        };
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddApplication();
        services.AddInfrastructure(configuration);
        services.SuppressManyServiceProvidersCreatedWarning();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var payouts = scope.ServiceProvider.GetRequiredService<IPayoutService>();
        var store = typeof(PayoutService).GetField("_saleStore", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(payouts);
        store.Should().BeOfType<PayoutSaleStore>("the stamp is protected by a reload under the row lock, which needs the store");
    }

    // --- Harness -----------------------------------------------------------------------------

    private string _parkedId = string.Empty;

    private ArdaNovaDbContext NewContext() => new(_options!);

    private static CreatePayoutRequestDto SaleRequest() => new()
    {
        SourceProjectTokenConfigId = ConfigId, SourceTokenAmount = UnitsSold, HolderClass = TokenHolderClass.CONTRIBUTOR,
    };

    private PayoutService NewService(ArdaNovaDbContext db, string runningKey)
    {
        _node.RunningKey = runningKey;
        var identity = new AzoaValueKeyIdentity(runningKey);
        var unitOfWork = new UnitOfWork(db);
        var mapper = MappingProfile.CreateMapper();
        var balances = new TokenBalanceService(
            new Repository<TokenBalance>(db), new Repository<ProjectTokenConfig>(db), unitOfWork, mapper, new Repository<TokenAllocation>(db));
        var exchange = new AzoaExchangeClient(
            new HttpClient(_node) { BaseAddress = new Uri("https://node.test") },
            NullLogger<AzoaExchangeClient>.Instance, Options.Create(new AzoaSettings()));
        var eligibility = new Mock<IAzoaValueEligibilityService>();
        eligibility.Setup(service => service.RequireReadyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AzoaCustodialAccountStatusDto>.Success(new AzoaCustodialAccountStatusDto
            {
                AvatarId = AvatarId.ToString("D"), Ready = true, Ownership = "custodial",
            }));
        var rates = new Mock<IProjectUnitRateSource>();
        rates.Setup(source => source.GetDeclaredRateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<DeclaredProjectUnitRate>.Success(new DeclaredProjectUnitRate(
                ConfigId, "1", "1", 0, "test", DateTimeOffset.UtcNow)));
        return new PayoutService(
            new Repository<PayoutRequest>(db), new Repository<ProjectTokenConfig>(db), unitOfWork, mapper, balances,
            Mock.Of<IExchangeService>(), eligibility.Object,
            new PayoutValueKeyGuard(db, identity, TimeProvider.System, NullLogger<PayoutValueKeyGuard>.Instance),
            exchange, rates.Object,
            allocationRepository: new Repository<TokenAllocation>(db),
            saleStore: new PayoutSaleStore(db),
            admission: new ExchangeAdmissionPolicy { NodeEnforcesAdmitBefore = true });
    }

    private async Task<T> NewServiceAndRunAsync<T>(string runningKey, Func<PayoutService, Task<T>> action)
    {
        await using var db = NewContext();
        return await action(NewService(db, runningKey));
    }

    private Task<Result<PayoutRequestDto>> ProcessAsync(string runningKey)
        => NewServiceAndRunAsync(runningKey, service => service.ProcessPayoutAsync(_parkedId));

    /// <summary>Quote then accept, the real member path; the row id is read back from the store.</summary>
    private async Task<Result<PayoutRequestDto>> AcceptQuoteAsync(string runningKey)
    {
        await using var db = NewContext();
        var service = NewService(db, runningKey);
        var quote = await service.CreateSaleQuoteAsync(UserId, new CreateUnitSaleQuote(ConfigId, TokenHolderClass.CONTRIBUTOR, UnitsSold));
        quote.IsSuccess.Should().BeTrue(quote.Error);
        return await service.AcceptSaleQuoteAsync(UserId, new AcceptUnitSaleQuote("sale-key-1", quote.Value!.QuoteId!));
    }

    /// <summary>The node executes the sale under the old key but the answer is lost; then time passes so absence would count as proof.</summary>
    private async Task ParkUnderOldKeyAsync()
    {
        _node.OnExchange = FakeNode.Behaviour.ExecuteButLoseTheAnswer;
        (await AcceptQuoteAsync(OldKey)).IsSuccess.Should().BeFalse("the answer never arrived, so the sale is parked");
        _node.Executed.Should().ContainSingle("the node did run the sale under the old key");
        await using var db = NewContext();
        var parked = await db.PayoutRequests.SingleAsync();
        _parkedId = parked.id;
        (parked.status, parked.valueKeyFingerprint).Should().Be((PayoutStatus.PROCESSING, OldFingerprint));
        await db.PayoutRequests.ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.requestedAt, DateTime.UtcNow.AddHours(-1))
            .SetProperty(item => item.exchangeAdmitBefore, DateTime.UtcNow.AddMinutes(-30)));
        _node.OnExchange = FakeNode.Behaviour.Settle;
    }

    private static PayoutRequest Parked(string id, string stamp, DateTime requestedAt) => new()
    {
        id = id, userId = UserId, sourceProjectTokenConfigId = ConfigId, sourceTokenAmount = 1,
        holderClass = TokenHolderClass.CONTRIBUTOR, status = PayoutStatus.PROCESSING, ardaMinorUnits = 100,
        requestedAt = requestedAt, processedAt = requestedAt, exchangeAdmitBefore = requestedAt.AddMinutes(5),
        valueKeyFingerprint = stamp, sendStartedAt = requestedAt,
    };

    private async Task SeedLegacyParkedSaleAsync()
    {
        _parkedId = "legacy";
        await using var db = NewContext();
        db.PayoutRequests.Add(new PayoutRequest
        {
            id = "legacy", userId = UserId, sourceProjectTokenConfigId = ConfigId, sourceTokenAmount = UnitsSold,
            holderClass = TokenHolderClass.CONTRIBUTOR, status = PayoutStatus.PROCESSING, ardaMinorUnits = 300,
            requestedAt = DateTime.UtcNow.AddHours(-1), processedAt = DateTime.UtcNow.AddHours(-1),
            exchangeAdmitBefore = DateTime.UtcNow.AddMinutes(-30),
        });
        await db.SaveChangesAsync();
        await db.TokenBalances.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.lockedBalance, (long)UnitsSold));
    }

    private async Task SeedPendingNeverSentSaleAsync()
    {
        await using var db = NewContext();
        db.PayoutRequests.Add(new PayoutRequest
        {
            id = "pending", userId = UserId, sourceProjectTokenConfigId = ConfigId, sourceTokenAmount = UnitsSold,
            holderClass = TokenHolderClass.CONTRIBUTOR, status = PayoutStatus.PENDING, ardaMinorUnits = 300,
            requestedAt = DateTime.UtcNow, exchangeAdmitBefore = DateTime.UtcNow.AddMinutes(5),
        });
        await db.SaveChangesAsync();
        await db.TokenBalances.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.lockedBalance, (long)UnitsSold));
    }

    private async Task<ParkedPayoutReconcileOutcome> RunWorkerAsync(string runningKey)
    {
        await using var db = NewContext();
        return await ParkedPayoutReconcilerService.ReconcileOnceAsync(
            new Repository<PayoutRequest>(db), NewService(db, runningKey),
            new ParkedPayoutReconcilerOptions { MinimumAge = TimeSpan.Zero }, DateTimeOffset.UtcNow,
            NullLogger.Instance, CancellationToken.None, AzoaValueKeyFingerprint.Of(runningKey));
    }

    private async Task<PayoutRequest> SaleAsync(string? id = null)
    {
        await using var db = NewContext();
        return await db.PayoutRequests.AsNoTracking().SingleAsync(item => id == null || item.id == id);
    }

    private async Task<(long Balance, long Locked)> BalanceAsync()
    {
        await using var db = NewContext();
        var row = await db.TokenBalances.AsNoTracking().SingleAsync();
        return (row.balance, row.lockedBalance);
    }

    private async Task<ValueKeyBlockedRows> BlockedAsync(string runningKey)
    {
        await using var db = NewContext();
        return await ValueKeyFixture.GuardFor(db, new AzoaValueKeyIdentity(runningKey)).CountBlockedAsync();
    }

    /// <summary>The node's HTTP edge. Receipts are scoped to the key that admitted the sale, so any other key reads NOT_FOUND.</summary>
    private sealed class FakeNode : HttpMessageHandler
    {
        public enum Behaviour { Settle, Unavailable, ExecuteButLoseTheAnswer }

        private readonly Dictionary<string, string> _executed = new();

        public string RunningKey { get; set; } = string.Empty;

        public Behaviour OnExchange { get; set; } = Behaviour.Settle;

        public List<(string Path, string Key)> Requests { get; } = new();

        public IEnumerable<(string Path, string Key)> Exchanges
            => Requests.Where(request => request.Path == "/api/exchange/" + AvatarId.ToString("D"));

        public IReadOnlyCollection<string> Executed => _executed.Keys;

        public void SeedExecuted(IEnumerable<string> keys, string admittedUnderKey)
        {
            foreach (var key in keys)
                _executed[key] = admittedUnderKey;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add((path, RunningKey));
            if (request.Method == HttpMethod.Get)
            {
                var key = path["/api/exchange/receipt/".Length..];
                return Task.FromResult(_executed.TryGetValue(key, out var admittedUnder) && admittedUnder == RunningKey
                    ? Json(HttpStatusCode.OK, Receipt)
                    : Json(HttpStatusCode.NotFound, """{"isError":true,"message":"none","result":null,"code":"NOT_FOUND"}"""));
            }

            var idempotencyKey = request.Headers.GetValues("Idempotency-Key").Single();
            if (OnExchange == Behaviour.Unavailable)
                return Task.FromResult(Json(HttpStatusCode.ServiceUnavailable, string.Empty));

            _executed[idempotencyKey] = RunningKey;
            return Task.FromResult(OnExchange == Behaviour.ExecuteButLoseTheAnswer
                ? Json(HttpStatusCode.GatewayTimeout, """{"isError":true,"message":"timeout","result":null,"code":"TIMEOUT"}""")
                : Json(HttpStatusCode.OK, Receipt));
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body)
            => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        private static readonly string Receipt = $$$"""
            {"isError":false,"message":"Exchange completed.","result":{"receiptReference":"rcpt-sale",
             "operationId":"{{{Guid.NewGuid():D}}}","state":"Confirmed","isTerminal":true,"requiresReconciliation":false,
             "replayed":false,"amountSpent":"3","amountReceived":"300"}}
            """;
    }
}
