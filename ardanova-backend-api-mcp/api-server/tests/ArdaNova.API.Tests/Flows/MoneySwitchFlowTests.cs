namespace ArdaNova.API.Tests.Flows;

using System.Net;
using System.Security.Claims;
using System.Text;
using ArdaNova.API.Controllers;
using ArdaNova.Application;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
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
using MapsterMapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Npgsql.NameTranslation;

/// <summary>
/// The four money off-switches (sponsorship, sell-back, on-ramp, cash-out), driven through the real
/// controller and service for each route with only the AZOA edge faked. See Azoa/AGENTS.md §Money switches.
/// </summary>
public sealed class MoneySwitchFlowTests
{
    private const string UserId = "user-1";
    private static readonly Guid AvatarId = Guid.Parse("6f27b1a4-6d34-4f6b-9d6c-a3d2f9c9c111");
    private static readonly MoneySwitches AllOn = new(true, true, true, true, true);

    public enum Route { AddFunds, SaleQuote, Sale, Withdraw, WithdrawAvailability, WithdrawDestination, LegacyQuote, Sellable }

    /// <summary>Each route is guarded by exactly its own switch; every other switch stays on.</summary>
    private static MoneySwitches OnlyOff(Route route) => route switch
    {
        Route.AddFunds => AllOn with { OnRamp = false },
        Route.SaleQuote or Route.Sale or Route.LegacyQuote or Route.Sellable => AllOn with { SaleBack = false },
        _ => AllOn with { CashOut = false },
    };

    [Theory]
    [InlineData(Route.AddFunds)]
    [InlineData(Route.SaleQuote)]
    [InlineData(Route.Sale)]
    [InlineData(Route.Withdraw)]
    [InlineData(Route.WithdrawAvailability)]
    [InlineData(Route.WithdrawDestination)]
    [InlineData(Route.LegacyQuote)]
    [InlineData(Route.Sellable)]
    public async Task SwitchOff_AnswersPaymentsNotConfigured_AndTheNodeIsNeverCalled(Route route)
    {
        var node = new RecordingNode();
        var sale = new SaleHarness();

        var response = await Send(route, OnlyOff(route), node, sale);

        response.StatusCode.Should().Be(403);
        MoneyCode(response).Should().Be(MoneyRefusalCodes.PaymentsNotConfigured);
        node.Requests.Should().BeEmpty("a switched-off route makes zero AZOA calls");
        sale.NodeCalls.Should().Be(0);
        sale.StoreTouched.Should().BeFalse("no quote or sale row is read or written");
    }

    [Theory]
    [InlineData(Route.AddFunds)]
    [InlineData(Route.Sale)]
    [InlineData(Route.Withdraw)]
    public async Task SwitchOn_TheSameRequestReachesTheNodeExactlyOnce(Route route)
    {
        var node = new RecordingNode();
        var sale = new SaleHarness();

        var response = await Send(route, AllOn, node, sale);

        if (MoneyCode(response) == MoneyRefusalCodes.PaymentsNotConfigured)
            Assert.Fail("The route still refused with payments_not_configured while its switch was on.");
        (node.Requests.Count + sale.NodeCalls).Should().Be(1);
    }

    [Fact]
    public async Task CapabilitiesRead_ReportsEverySwitch()
    {
        var node = new RecordingNode { Answer = _ => Json(HttpStatusCode.OK, """{"isError":false,"result":{"available":true}}""") };
        var switches = new MoneySwitches(Sponsorship: true, SaleBack: false, OnRamp: true, CashOut: false, AccountHandoff: true);
        var controller = AddFunds(switches, node);

        var reported = await ReadSwitchesAsync(controller);

        reported.Flag("sponsorship").Should().BeTrue();
        reported.Flag("saleBack").Should().BeFalse();
        reported.Flag("onRamp").Should().BeTrue();
        reported.Flag("cashOut").Should().BeFalse();
        reported.Flag("accountHandoff").Should().BeTrue();
        reported.EnforceFundingAuthorization.Should().BeFalse();
    }

    internal static async Task<SwitchReport> ReadSwitchesAsync(AddFundsController controller)
    {
        var ok = (await controller.Capabilities(CancellationToken.None)).Should().BeOfType<OkObjectResult>().Subject;
        var body = ok.Value!;
        var switches = body.GetType().GetProperty("switches")!.GetValue(body)!;
        return new SwitchReport(
            name => (bool)switches.GetType().GetProperty(name)!.GetValue(switches)!,
            (bool)body.GetType().GetProperty("enforceFundingAuthorization")!.GetValue(body)!);
    }

    internal sealed record SwitchReport(Func<string, bool> Flag, bool EnforceFundingAuthorization);

    [Fact]
    public void SwitchesDefaultOff_WhenNothingOrGarbageIsConfigured()
    {
        var empty = MoneySwitches.FromConfiguration(new ConfigurationBuilder().Build());
        var garbage = MoneySwitches.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                [MoneySwitches.SponsorshipKey] = "yes please",
                [MoneySwitches.SaleBackKey] = "1",
                [MoneySwitches.OnRampKey] = "",
                [MoneySwitches.CashOutKey] = "on",
                [MoneySwitches.AccountHandoffKey] = "yes",
            }).Build());

        empty.Should().Be(MoneySwitches.AllOff);
        garbage.Should().Be(MoneySwitches.AllOff, "only a literal true switches money on");
    }

    // -- boot: four keys must be distinct in Production --------------------------------------------

    private static readonly string[] KeyNames = ["Custody", "Value", "Quest", "Issuance"];

    public static TheoryData<int, int> EveryPairOfKeys => new()
    {
        { 0, 1 }, { 0, 2 }, { 0, 3 }, { 1, 2 }, { 1, 3 }, { 2, 3 },
    };

    [Theory]
    [MemberData(nameof(EveryPairOfKeys))]
    public void Production_RefusesToBoot_WhenAnyTwoOfTheFourKeysAreEqual(int first, int second)
    {
        var keys = DistinctKeys();
        keys[second] = keys[first];

        var boot = () => BootInfrastructure("Production", keys);

        boot.Should().Throw<InvalidOperationException>().WithMessage("*different scoped API keys*");
    }

    [Fact]
    public void Production_FourDistinctKeys_PassTheSeparationCheck_AndEqualKeysAreFineOutsideProduction()
    {
        var distinct = () => BootInfrastructure("Production", DistinctKeys());
        var shared = () => BootInfrastructure("Staging", Enumerable.Repeat(new string('s', 48), 4).ToArray());

        // Production may still refuse for other reasons (economy mode); only the separation message is under test.
        try { distinct(); } catch (InvalidOperationException failure) { failure.Message.Should().NotContain("different scoped API keys"); }
        try { shared(); } catch (InvalidOperationException failure) { failure.Message.Should().NotContain("different scoped API keys"); }
    }

    private static string[] DistinctKeys()
        => KeyNames.Select(name => name.ToLowerInvariant() + "-" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")).ToArray();

    private static void BootInfrastructure(string environment, string[] keys)
    {
        var configuration = new ConfigurationManager
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=ardanova_di_test;Username=postgres;Password=not-used",
            ["Azoa:BaseUrl"] = "https://azoa.example",
            ["Azoa:CustodyApiKey"] = keys[0],
            ["Azoa:ValueApiKey"] = keys[1],
            ["Azoa:QuestApiKey"] = keys[2],
            ["Azoa:IssuanceApiKey"] = keys[3],
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration, environment);
    }

    // -- harness: real controllers over the faked AZOA edge ----------------------------------------

    private async Task<ObjectResult> Send(Route route, MoneySwitches switches, RecordingNode node, SaleHarness sale)
    {
        IActionResult result = route switch
        {
            Route.AddFunds => await BeginAddFunds(AddFunds(switches, node)),
            Route.SaleQuote => await Payouts(sale.Service, null, switches)
                .CreateSaleQuote(new CreateUnitSaleQuote("c", TokenHolderClass.CONTRIBUTOR, 1), CancellationToken.None),
            Route.Sale => await Payouts(sale.Service, null, switches)
                .AcceptSaleQuote(new AcceptUnitSaleQuote("key", sale.QuoteId), CancellationToken.None),
            Route.WithdrawAvailability => await Payouts(sale.Service, CashOutService(node), switches)
                .GetWithdrawAvailability(CancellationToken.None),
            Route.WithdrawDestination => await Payouts(sale.Service, CashOutService(node), switches)
                .GetWithdrawDestination(CancellationToken.None),
            Route.LegacyQuote => await Payouts(sale.Service, CashOutService(node), switches)
                .QuoteSale("c", TokenHolderClass.CONTRIBUTOR, 1, CancellationToken.None),
            Route.Sellable => await Payouts(sale.Service, CashOutService(node), switches)
                .GetSellableUnits(CancellationToken.None),
            _ => await Payouts(sale.Service, CashOutService(node), switches)
                .Withdraw(new WithdrawRequestDto { RequestKey = "key-1", AmountMinorUnits = 500 }, CancellationToken.None),
        };
        return result.Should().BeAssignableTo<ObjectResult>().Subject;
    }

    private static async Task<IActionResult> BeginAddFunds(AddFundsController controller)
    {
        controller.Request.Headers["X-Idempotency-Key"] = "stable-key-1";
        return await controller.Begin(new AddFundsRequestDto { AmountMinorUnits = 500 }, CancellationToken.None);
    }

    private static string? MoneyCode(ObjectResult response)
        => (string?)response.Value?.GetType().GetProperty("code")?.GetValue(response.Value);

    internal static AddFundsController AddFunds(
        MoneySwitches switches,
        RecordingNode node,
        FundingAuthorizationOptions? authorization = null,
        IFundingAuthorizationFacts? facts = null)
    {
        var fiatRail = new AzoaFiatRailGateway(
            new HttpClient(node) { BaseAddress = new Uri("https://azoa.example") },
            NullLogger<AzoaFiatRailGateway>.Instance,
            new ArdaOnRampOptions { Enabled = true });
        var accounts = new Mock<IAzoaCustodialAccountService>();
        var ready = Result<AzoaCustodialAccountStatusDto>.Success(
            new AzoaCustodialAccountStatusDto { AvatarId = AvatarId.ToString(), Ready = true });
        accounts.Setup(service => service.GetStatusAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(ready);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AddFundsController.ClientBaseUrlConfigurationKey] = "https://app.example.test",
            })
            .Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Testing");

        return new AddFundsController(
            fiatRail,
            ReadyEligibility(ready),
            accounts.Object,
            configuration,
            environment.Object,
            NullLogger<AddFundsController>.Instance,
            switches,
            authorization ?? new FundingAuthorizationOptions(false),
            facts ?? Mock.Of<IFundingAuthorizationFacts>())
        {
            ControllerContext = new ControllerContext { HttpContext = HttpContextFor() },
        };
    }

    private static IAzoaValueEligibilityService ReadyEligibility(Result<AzoaCustodialAccountStatusDto> ready)
    {
        var eligibility = new Mock<IAzoaValueEligibilityService>();
        eligibility
            .Setup(v => v.RequireReadyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ready);
        return eligibility.Object;
    }

    private static PayoutsController Payouts(IPayoutService payouts, ICashOutService? cashOut, MoneySwitches switches)
        => new(payouts, cashOut, switches)
        {
            ControllerContext = new ControllerContext { HttpContext = HttpContextFor() },
        };

    /// <summary>The real cash-out path: PayoutService over the real AzoaCashOutClient and the faked HTTP edge.</summary>
    private static PayoutService CashOutService(RecordingNode node)
    {
        var cashOutNode = new AzoaCashOutClient(
            new HttpClient(node) { BaseAddress = new Uri("https://azoa.example") },
            NullLogger<AzoaCashOutClient>.Instance);
        var users = new Mock<IRepository<User>>();
        users.Setup(repository => repository.GetByIdAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { id = UserId, azoaAvatarId = AvatarId.ToString() });
        return new PayoutService(
            new Mock<IRepository<PayoutRequest>>().Object,
            new Mock<IRepository<ProjectTokenConfig>>().Object,
            new Mock<IUnitOfWork>().Object,
            new Mock<IMapper>().Object,
            new Mock<ITokenBalanceService>().Object,
            new Mock<IExchangeService>().Object,
            ReadyEligibility(Result<AzoaCustodialAccountStatusDto>.Success(new()
            {
                AvatarId = AvatarId.ToString(), Ready = true, Ownership = "claimed", Consent = "granted",
                ConsentScopes = ["transfer:sign"], ConsentExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
            })),
            valueKeyGuard: Mock.Of<IPayoutValueKeyGuard>(),
            cashOutNode: cashOutNode,
            userRepository: users.Object,
            cashOutIntents: new CashOutIntentStore(IntentRepository(), new Mock<IUnitOfWork>().Object,
                new Mock<ICashOutIntentLock>().Object, TimeProvider.System, NullLogger<CashOutIntentStore>.Instance));
    }

    /// <summary>A list-backed intent repository: the switch tests have no database, only a store that exists.</summary>
    private static IRepository<CashOutIntent> IntentRepository()
    {
        var rows = new List<CashOutIntent>();
        var repository = new Mock<IRepository<CashOutIntent>>();
        repository.Setup(r => r.AddAsync(It.IsAny<CashOutIntent>(), It.IsAny<CancellationToken>()))
            .Callback<CashOutIntent, CancellationToken>((row, _) => rows.Add(row))
            .ReturnsAsync((CashOutIntent row, CancellationToken _) => row);
        repository.Setup(r => r.FindOneAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CashOutIntent, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<CashOutIntent, bool>> predicate, CancellationToken _) => rows.FirstOrDefault(predicate.Compile()));
        return repository.Object;
    }

    private static DefaultHttpContext HttpContextFor() => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId)], "test")),
    };

    private static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>The AZOA HTTP edge: records every request and answers one canned reply (a node refusal unless told otherwise).</summary>
    internal sealed class RecordingNode : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; init; } = _ => Json(
            HttpStatusCode.OK,
            """{"isError":false,"result":{"id":"c1","status":"requested","statusMessage":"On its way.","amountMinorUnits":500,"currencyCode":"USD","requestedAt":"2026-01-01T00:00:00Z"}}""");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Answer(request));
        }
    }

    /// <summary>
    /// The real sale service whose exchange node and sale store are recorded. The store holds one admitted
    /// request under the key, so accepting it re-reads the node's receipt: the single AZOA call.
    /// </summary>
    private sealed class SaleHarness
    {
        public string QuoteId { get; } = Guid.NewGuid().ToString("N");

        public int NodeCalls { get; private set; }

        public bool StoreTouched { get; private set; }

        public PayoutService Service { get; }

        public SaleHarness()
        {
            var row = new PayoutRequest
            {
                id = "p", userId = UserId, sourceProjectTokenConfigId = "c", sourceTokenAmount = 1,
                holderClass = TokenHolderClass.CONTRIBUTOR, status = PayoutStatus.PROCESSING, quoteId = QuoteId,
            };
            var rows = new Mock<IRepository<PayoutRequest>>();
            rows.Setup(r => r.GetByIdAsync(row.id, It.IsAny<CancellationToken>())).ReturnsAsync(row);
            var store = new Mock<IPayoutSaleStore>();
            store.Setup(s => s.LockPayoutAsync(row.id, It.IsAny<CancellationToken>())).ReturnsAsync(row);
            store.Setup(s => s.ReadRequestAsync(UserId, "key", It.IsAny<CancellationToken>()))
                .Callback(() => StoreTouched = true).ReturnsAsync(row);
            store.Setup(s => s.AddQuoteAsync(It.IsAny<PayoutSaleQuote>(), It.IsAny<CancellationToken>()))
                .Callback(() => StoreTouched = true).Returns(Task.CompletedTask);
            var mapper = new Mock<IMapper>();
            mapper.Setup(m => m.Map<PayoutRequestDto>(It.IsAny<PayoutRequest>()))
                .Returns((PayoutRequest r) => new PayoutRequestDto { Id = r.id, Status = r.status });
            var node = new Mock<IAzoaExchangeNode>();
            node.Setup(n => n.GetReceiptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback(() => NodeCalls++)
                .ReturnsAsync(Result<ArdaNovaExchangeReceipt>.NotFound("absent"));
            Service = new PayoutService(
                rows.Object, Mock.Of<IRepository<ProjectTokenConfig>>(), Mock.Of<IUnitOfWork>(), mapper.Object,
                Mock.Of<ITokenBalanceService>(), Mock.Of<IExchangeService>(), Mock.Of<IAzoaValueEligibilityService>(),
                Mock.Of<IPayoutValueKeyGuard>(), node.Object, saleStore: store.Object);
        }
    }
}

/// <summary>
/// Sponsorship on a real Postgres: the switch and the funding authorization policy both refuse before any
/// row is written or the node is asked. Needs <c>ARDANOVA_TEST_POSTGRES</c>; otherwise every test is SKIPPED.
/// </summary>
[Trait("Category", "Database")]
public sealed class MoneySwitchSponsorshipFlowTests : IAsyncLifetime
{
    private const string SponsorId = "sponsor-switch";
    private const string OwnerId = "owner-switch";
    private const string ProjectId = "project-switch";
    private const string ConfigId = "config-switch";
    private const string AwardAssetId = "asset-def-project";
    private const string PaymentAssetId = "asset-def-arda";
    private const string ExchangeReceipt =
        """{"isError":false,"message":"Exchange completed.","result":{"receiptReference":"rcpt-switch","operationId":"{OP}","state":"Confirmed","isTerminal":true,"requiresReconciliation":false,"replayed":false,"amountSpent":"900","amountReceived":"300"}}""";

    private static readonly Guid AvatarId = Guid.Parse("4b3e1f0a-8c2d-4e6f-9a1b-2c3d4e5f6a7b");

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;
    private int _exchangeCalls;

    public enum Facts { NothingSeeded, FullyAuthorized, PolicyRetired, PaymentAssetMissing, AwardScaleMismatch, AmbiguousPaymentAsset }

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_w1_money_kill_switches_" + Guid.NewGuid().ToString("N")[..8],
        };
        var translator = new NpgsqlNullNameTranslator();
        var enumTypes = typeof(EconomicOutboxStatus).Assembly.GetTypes()
            .Where(type => type.IsEnum && type.Namespace == "ArdaNova.Domain.Models.Enums")
            .ToList();
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var enumType in enumTypes)
            dataSourceBuilder.MapEnum(enumType, enumType.Name, translator);
        _dataSource = dataSourceBuilder.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>()
            .UseNpgsql(_dataSource, npgsql =>
            {
                foreach (var enumType in enumTypes)
                    npgsql.MapEnum(enumType, enumType.Name, "public", translator);
            })
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options;

        await using var context = NewContext();
        await context.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        if (_options is null)
            return;
        await using (var context = NewContext())
            await context.Database.EnsureDeletedAsync();
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
    }

    [PostgresFact]
    public async Task SponsorshipSwitchOff_Answers403PaymentsNotConfigured_WritesNothing_AndNeverAsksTheNode()
    {
        await SeedAsync(Facts.FullyAuthorized);

        var answer = await CheckoutAsync(MoneySwitches.AllOff with { SaleBack = true, OnRamp = true, CashOut = true }, enforce: true);

        answer.Status.Should().Be(403);
        answer.Code.Should().Be(MoneyRefusalCodes.PaymentsNotConfigured);
        await AssertNothingWrittenAsync();
    }

    [PostgresTheory]
    [InlineData(Facts.NothingSeeded)]
    [InlineData(Facts.PolicyRetired)]
    [InlineData(Facts.PaymentAssetMissing)]
    [InlineData(Facts.AwardScaleMismatch)]
    [InlineData(Facts.AmbiguousPaymentAsset)]
    public async Task AuthorizationPolicy_RefusesBeforeAnyRowOrExchange(Facts facts)
    {
        await SeedAsync(facts);

        var answer = await CheckoutAsync(AllOn, enforce: true);

        answer.Status.Should().Be(400);
        answer.Code.Should().Be(MoneyRefusalCodes.Definite, "nothing was admitted, so the saved key is released");
        await AssertNothingWrittenAsync();
    }

    [PostgresFact]
    public async Task AuthorizationPolicy_Passes_OneIntentIsWrittenWithItsAuthorizationFacts_AndTheNodeIsAskedOnce()
    {
        await SeedAsync(Facts.FullyAuthorized);

        var answer = await CheckoutAsync(AllOn, enforce: true);

        answer.Status.Should().Be(200);
        _exchangeCalls.Should().Be(1);
        await using var context = NewContext();
        var intent = (await context.FundingIntents.AsNoTracking().ToListAsync()).Should().ContainSingle().Subject;
        intent.paymentAssetDefinitionId.Should().Be(PaymentAssetId);
        intent.awardAssetDefinitionId.Should().Be(AwardAssetId);
        intent.projectTokenPolicyId.Should().NotBeNull();
    }

    [PostgresFact]
    public async Task EnforcementSwitchedOff_AdmitsWithoutAssetDefinitions_SoTheLiveEconomyKeepsWorking()
    {
        await SeedAsync(Facts.NothingSeeded);

        var answer = await CheckoutAsync(AllOn, enforce: false);

        answer.Status.Should().Be(200);
        _exchangeCalls.Should().Be(1);
    }

    private static readonly MoneySwitches AllOn = new(true, true, true, true, true);

    [PostgresTheory]
    [InlineData(Facts.NothingSeeded, true, false)]
    [InlineData(Facts.FullyAuthorized, true, true)]
    [InlineData(Facts.NothingSeeded, false, true)]
    public async Task CapabilitiesSponsorship_AgreesWithWhatCheckoutWouldDo(Facts facts, bool enforce, bool expectedOpen)
    {
        await SeedAsync(facts);
        var services = new ServiceCollection();
        services.AddScoped<ArdaNova.Application.Common.Interfaces.IRepository<AssetDefinition>>(
            _ => new Repository<AssetDefinition>(NewContext()));
        var factsReader = new FundingAuthorizationFacts(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
        var controller = MoneySwitchFlowTests.AddFunds(
            AllOn,
            new MoneySwitchFlowTests.RecordingNode
            {
                Answer = _ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"isError":false,"result":{"available":true}}""", Encoding.UTF8, "application/json"),
                },
            },
            new FundingAuthorizationOptions(enforce),
            factsReader);

        var report = await MoneySwitchFlowTests.ReadSwitchesAsync(controller);

        report.Flag("sponsorship").Should().Be(expectedOpen);
        report.EnforceFundingAuthorization.Should().Be(enforce);
        (await CheckoutAsync(AllOn, enforce)).Status.Should().Be(expectedOpen ? 200 : 400, "capabilities and checkout must agree");
    }

    private async Task AssertNothingWrittenAsync()
    {
        await using var context = NewContext();
        (await context.FundingIntents.CountAsync()).Should().Be(0);
        (await context.EconomicSettlements.CountAsync()).Should().Be(0);
        (await context.EconomicOutboxes.CountAsync()).Should().Be(0);
        _exchangeCalls.Should().Be(0, "a refusal never sends the exchange (readiness reads may still have run)");
    }

    private async Task<(int Status, string? Code)> CheckoutAsync(MoneySwitches switches, bool enforce)
    {
        await using var context = NewContext();
        var service = NewService(context, enforce);
        var controller = new FundingIntentsController(service, switches)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, SponsorId)], "test")),
                },
            },
        };
        controller.Request.Headers["X-Idempotency-Key"] = Guid.NewGuid().ToString("D");

        var result = await controller.CreateCheckout(
            new CreateFundingIntentDto { ProjectTokenConfigId = ConfigId, Amount = "9.00", DisclosureVersion = "funding-disclosure-v1" },
            CancellationToken.None);

        if (result is OkObjectResult)
            return (200, null);
        var refusal = result.Should().BeAssignableTo<ObjectResult>().Subject;
        return (refusal.StatusCode ?? 0, (string?)refusal.Value!.GetType().GetProperty("code")?.GetValue(refusal.Value));
    }

    private FundingIntentService NewService(ArdaNovaDbContext context, bool enforce)
    {
        var ready = Result<AzoaCustodialAccountStatusDto>.Success(new()
        {
            AvatarId = AvatarId.ToString("D"), WalletId = "wallet", WalletAddress = "address",
            IdentityReady = true, KycReady = true, KycStatus = AzoaKycStatus.Approved, WalletReady = true, Ready = true,
        });
        var eligibility = new Mock<IAzoaValueEligibilityService>();
        eligibility
            .Setup(service => service.RequireReadyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ready);
        var node = new CountingNode(this);
        var gateway = new AzoaSettlementGateway(
            new AzoaExchangeClient(
                new HttpClient(node) { BaseAddress = new Uri("https://node.test") },
                NullLogger<AzoaExchangeClient>.Instance,
                Microsoft.Extensions.Options.Options.Create(new AzoaSettings())),
            eligibility.Object,
            new AzoaSettlementGatewayCapability("node-switch", true, DateTimeOffset.UtcNow.AddDays(1)),
            TimeProvider.System,
            NullLogger<AzoaSettlementGateway>.Instance,
            ValueKeyFixture.GuardFor(context));
        var rate = new Mock<IProjectUnitRateSource>();
        rate.Setup(source => source.GetDeclaredRateAsync(ConfigId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<DeclaredProjectUnitRate>.Success(new DeclaredProjectUnitRate(
                ProjectTokenConfigId: ConfigId, ArdaPerWholeProjectUnit: "3.00", UsdMajorUnitsPerWholeProjectUnit: "0.03",
                ProjectUnitDecimals: 2, Source: "test:rate", DeclaredAt: DateTimeOffset.UtcNow, Version: null)));
        var gate = new Mock<IProjectGateService>();
        gate.Setup(service => service.EvaluateGate1Async(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<GateTransitionResultDto>.Success(new GateTransitionResultDto()));
        var readiness = new Mock<IFundingSettlementReadiness>();
        readiness.SetupGet(item => item.IsReady).Returns(true);

        return new FundingIntentService(
            new Repository<User>(context),
            new Repository<Project>(context),
            new Repository<ProjectTokenConfig>(context),
            new Repository<FundingIntent>(context),
            new Repository<EconomicSettlement>(context),
            new Repository<EconomicOutbox>(context),
            new Repository<ProjectInvestment>(context),
            new Repository<PlatformTreasuryTransaction>(context),
            new Repository<PlatformTreasury>(context),
            gateway,
            rate.Object,
            gate.Object,
            readiness.Object,
            eligibility.Object,
            new ArdaNova.Infrastructure.UnitOfWork.UnitOfWork(context),
            new Repository<FundingIntentVoid>(context),
            new EconomicOutboxLeaseStore(context, ValueKeyFixture.Identity),
            new Repository<AssetDefinition>(context),
            new Repository<ProjectTokenPolicy>(context),
            new FundingAuthorizationOptions(enforce));
    }

    private async Task SeedAsync(Facts facts)
    {
        var now = DateTime.UtcNow;
        var seedAssets = facts != Facts.NothingSeeded;
        await using var context = NewContext();
        if (seedAssets)
        {
            context.AssetDefinitions.Add(new AssetDefinition
            {
                id = AwardAssetId, kind = AssetDefinitionKind.PROJECT_UTILITY, chainType = "Algorand", chainNetwork = "TestNet",
                canonicalAssetId = "9001", symbol = "PROJ", displayName = "Project Units",
                scale = facts == Facts.AwardScaleMismatch ? 6 : 2, createdAt = now,
            });
            if (facts != Facts.PaymentAssetMissing)
            {
                context.AssetDefinitions.Add(new AssetDefinition
                {
                    id = PaymentAssetId, kind = AssetDefinitionKind.ECOSYSTEM_UTILITY, chainType = "Algorand", chainNetwork = "TestNet",
                    canonicalAssetId = "9002", symbol = "ARDA", displayName = "ArdaNova", scale = 2, createdAt = now,
                });
            }
            if (facts == Facts.AmbiguousPaymentAsset)
            {
                context.AssetDefinitions.Add(new AssetDefinition
                {
                    id = PaymentAssetId + "-twin", kind = AssetDefinitionKind.ECOSYSTEM_UTILITY, chainType = "Algorand", chainNetwork = "TestNet",
                    canonicalAssetId = "9003", symbol = "ARDA", displayName = "ArdaNova twin", scale = 2, createdAt = now,
                });
            }

            await context.SaveChangesAsync();
        }

        context.Users.AddRange(
            new User { id = SponsorId, email = "sponsor@switch.test", createdAt = now, updatedAt = now },
            new User { id = OwnerId, email = "owner@switch.test", createdAt = now, updatedAt = now });
        context.Projects.Add(new Project
        {
            id = ProjectId, title = "A project people back", slug = "a-project-people-back",
            status = ProjectStatus.PUBLISHED, commerceEnabled = true, createdById = OwnerId, createdAt = now, updatedAt = now,
        });
        context.ProjectTokenConfigs.Add(new ProjectTokenConfig
        {
            id = ConfigId, projectId = ProjectId, assetId = "asset-switch", assetName = "Project Units", unitName = "PROJ",
            assetScale = 2, status = ProjectTokenStatus.ACTIVE, gateStatus = ProjectGateStatus.FUNDING,
            totalSupply = 1_000, investorPartitionSupply = 1_000, fundingGoal = 1_000d, assetChain = "Algorand",
            treasuryChain = "Algorand", treasuryReference = ProjectId, treasuryAddress = "TREASURY-ADDRESS",
            treasuryResolvedAt = now, partitionsDeclaredAt = now, createdAt = now, updatedAt = now,
            assetDefinitionId = seedAssets ? AwardAssetId : null,
        });
        await context.SaveChangesAsync();
        if (!seedAssets)
            return;

        context.ProjectTokenPolicies.Add(new ProjectTokenPolicy
        {
            id = "policy-switch", projectId = ProjectId, assetDefinitionId = AwardAssetId, version = 1,
            termsHash = new string('a', 64), allocationRules = "{}", effectiveFrom = now.AddDays(-2), createdAt = now,
            retiredAt = facts == Facts.PolicyRetired ? now.AddDays(-1) : null,
        });
        await context.SaveChangesAsync();
    }

    private ArdaNovaDbContext NewContext() => new(_options!);

    /// <summary>The node's exchange route: counts calls and answers an accepted receipt.</summary>
    private sealed class CountingNode(MoneySwitchSponsorshipFlowTests owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.StartsWith("/api/exchange/receipt/", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    Content = new StringContent(
                        """{"isError":true,"code":"NOT_FOUND","message":"No exchange under this key."}""",
                        Encoding.UTF8, "application/json"),
                });
            }

            owner._exchangeCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    ExchangeReceipt.Replace("{OP}", Guid.NewGuid().ToString("D")), Encoding.UTF8, "application/json"),
            });
        }
    }
}

/// <summary>
/// The production container (AddInfrastructure + AddApplication) hands the switches to every money controller
/// and the funding service: with nothing configured, every route refuses.
/// </summary>
public sealed class MoneySwitchCompositionTests
{
    private static ServiceProvider Container(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(
                settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=ardanova_di_test;Username=postgres;Password=not-used",
            })
            .Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Staging");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(environment.Object);
        services.AddApplication();
        services.AddInfrastructure(configuration, "Staging");
        services.SuppressManyServiceProvidersCreatedWarning();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static T Build<T>(IServiceProvider provider) where T : ControllerBase
    {
        var controller = ActivatorUtilities.CreateInstance<T>(provider);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-1")], "test")),
            },
        };
        return controller;
    }

    [Fact]
    public async Task NothingConfigured_EveryMoneyRouteRefusesFromTheRealContainer()
    {
        using var provider = Container();
        using var scope = provider.CreateScope();
        var resolved = scope.ServiceProvider;

        var funding = Build<FundingIntentsController>(resolved);
        funding.Request.Headers["X-Idempotency-Key"] = Guid.NewGuid().ToString("D");
        var checkout = await funding.CreateCheckout(
            new CreateFundingIntentDto { ProjectTokenConfigId = "c", Amount = "9.00", DisclosureVersion = "v1" },
            CancellationToken.None);

        var addFunds = Build<AddFundsController>(resolved);
        addFunds.Request.Headers["X-Idempotency-Key"] = "k";
        var begin = await addFunds.Begin(new AddFundsRequestDto { AmountMinorUnits = 500 }, CancellationToken.None);

        var payouts = Build<PayoutsController>(resolved);
        var sale = await payouts.AcceptSaleQuote(new AcceptUnitSaleQuote("key", Guid.NewGuid().ToString("N")), CancellationToken.None);
        var withdraw = await payouts.Withdraw(new WithdrawRequestDto { RequestKey = "k", AmountMinorUnits = 500 }, CancellationToken.None);

        foreach (var result in new[] { checkout, begin, sale, withdraw })
        {
            var refusal = result.Should().BeAssignableTo<ObjectResult>().Subject;
            refusal.StatusCode.Should().Be(403);
            refusal.Value!.GetType().GetProperty("code")!.GetValue(refusal.Value).Should().Be(MoneyRefusalCodes.PaymentsNotConfigured);
        }

        resolved.GetRequiredService<FundingAuthorizationOptions>().Enforce.Should().BeTrue("enforcement defaults on");
        resolved.GetRequiredService<IFundingIntentService>().Should().NotBeNull("the service resolves only because the container supplies its options");
    }

    [Fact]
    public void ConfiguredSwitches_ReachTheContainerAsConfigured()
    {
        using var provider = Container(
            (MoneySwitches.SponsorshipKey, "true"),
            (MoneySwitches.CashOutKey, "true"),
            ("Azoa:BaseUrl", "https://azoa.example"),
            ("Azoa:ValueApiKey", "value-key-for-the-composition-test"),
            ("Azoa:EnforceFundingAuthorization", "false"));

        provider.GetRequiredService<MoneySwitches>().Should().Be(new MoneySwitches(true, false, false, true, false));
        provider.GetRequiredService<FundingAuthorizationOptions>().Enforce.Should().BeFalse();
    }
}
