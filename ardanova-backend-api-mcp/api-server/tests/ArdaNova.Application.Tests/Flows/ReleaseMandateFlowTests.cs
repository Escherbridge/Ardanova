namespace ArdaNova.Application.Tests.Flows;

using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Azoa;
using ArdaNova.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Npgsql.NameTranslation;

/// <summary>Matured worker windows released through AZOA's mandate door: real Postgres, AZOA faked at HTTP.</summary>
[Trait("Category", "Database")]
public sealed class ReleaseMandateFlowTests : IAsyncLifetime
{
    private static readonly Guid Tenant = Guid.Parse("7d1c3a52-0f7e-4c86-9b1d-2a3e4f5a6b7c");
    private static readonly Guid WorkerAvatar = Guid.Parse("1b2c3d4e-5f60-4718-8293-a4b5c6d7e8f9");
    private static readonly Guid WorkerWallet = Guid.Parse("9a8b7c6d-5e4f-4321-8fed-cba987654321");
    private static readonly DateTimeOffset Window = DateTimeOffset.Parse("2027-01-23T00:00:00Z");
    private const string WindowHoldId = "award-alloc-1-window";

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _source;
    private readonly FakeAzoa _azoa = new();

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
            { Database = "ardanova_w2_release_mandate_" + Guid.NewGuid().ToString("N")[..8] };
        var enums = typeof(AllocationStatus).Assembly.GetTypes().Where(t => t.IsEnum && t.Namespace == "ArdaNova.Domain.Models.Enums").ToList();
        var translator = new NpgsqlNullNameTranslator();
        var source = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var type in enums) source.MapEnum(type, type.Name, translator);
        _source = source.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(_source, pg =>
        {
            foreach (var type in enums) pg.MapEnum(type, type.Name, "public", translator);
        }).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options;

        await using var db = NewContext();
        await db.Database.EnsureCreatedAsync();
        var now = DateTime.UtcNow;
        db.Users.Add(new User { id = "owner", email = "owner@example.test", createdAt = now, updatedAt = now });
        db.Users.Add(new User { id = "worker", email = "worker@example.test", createdAt = now, updatedAt = now,
            azoaAvatarId = WorkerAvatar.ToString(), azoaWalletId = WorkerWallet.ToString(), azoaWalletAddress = "WORKERWALLETADDRESS" });
        db.Projects.Add(new Project { id = "project", slug = "mandate-project", title = "Mandate project", createdById = "owner", createdAt = now, updatedAt = now });
        db.ProjectTokenConfigs.Add(new ProjectTokenConfig { id = "config", projectId = "project", unitName = "Units",
            gateStatus = ProjectGateStatus.ACTIVE, createdAt = now, updatedAt = now });
        db.TokenAllocations.Add(new TokenAllocation { id = "alloc-1", projectTokenConfigId = "config", recipientUserId = "worker",
            tokenAmount = 500, status = AllocationStatus.DISTRIBUTED, holderClass = TokenHolderClass.CONTRIBUTOR,
            holdChain = "Algorand", holdId = "award-alloc-1", holdState = AzoaHoldStates.ReleasedIntoHold,
            workerHoldId = WindowHoldId, workerHoldState = AzoaHoldStates.Held, workerHoldReleasesAt = Window.UtcDateTime,
            createdAt = now, updatedAt = now.AddDays(-60) });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_options is null) return;
        await using (var db = NewContext()) await db.Database.EnsureDeletedAsync();
        if (_source is not null) await _source.DisposeAsync();
    }

    [PostgresFact]
    public async Task SwitchOffMakesNoCallAndLeavesTheWindowHeld()
    {
        var sweep = await Service(ReleaseMandateSwitch.Off).SweepAsync(Window.AddDays(1));

        sweep.Should().Be(ReleaseMandateSweep.Nothing);
        _azoa.Calls.Should().BeEmpty();
        (await StateAsync()).Should().Be(AzoaHoldStates.Held);
    }

    [PostgresFact]
    public async Task WindowNotYetMaturedSendsNothing()
    {
        await Service().SweepAsync(Window.AddMinutes(-1));

        _azoa.Calls.Should().BeEmpty();
        (await StateAsync()).Should().Be(AzoaHoldStates.Held);
    }

    [PostgresFact]
    public async Task MaturedWindowGetsOneMandateAndIsMarkedReleasedOnlyFromTheReceipt()
    {
        var at = Window.AddMinutes(1);
        await Service().SweepAsync(at);

        _azoa.Offers.Should().ContainSingle();
        _azoa.Mandates.Should().ContainSingle().Which.Value.Should().Be("Active");
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active, "an accepted mandate is not yet a release");

        var offer = JsonDocument.Parse(_azoa.Offers[0]).RootElement;
        offer.GetProperty("terms").GetProperty("notBefore").GetDateTimeOffset().Should().Be(Window);
        offer.GetProperty("terms").GetProperty("recipient").GetProperty("id").GetGuid().Should().Be(WorkerWallet);
        offer.GetProperty("terms").GetProperty("recipient").GetProperty("ownerUserId").GetGuid().Should().Be(WorkerAvatar);
        offer.GetProperty("holdVersion").GetInt64().Should().Be(FakeAzoa.HoldVersion);

        // Inside the lease nothing is re-polled; AZOA's worker then completes the release.
        await Service().SweepAsync(at.AddMinutes(1));
        _azoa.Complete("operation-1");
        await Service().SweepAsync(at.AddMinutes(10));

        (await StateAsync()).Should().Be(ReleaseMandateStates.Released);
        await using var db = NewContext();
        (await db.TokenAllocations.SingleAsync(row => row.id == "alloc-1")).holdSyncedAt.Should().Be(at.AddMinutes(10).UtcDateTime);
        _azoa.Offers.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task TimeoutStaysInProgressAndTheRetrySendsTheSameKeyAndBytes()
    {
        _azoa.TimeOutNextOffer = true;
        var at = Window.AddMinutes(1);
        var first = await Service().SweepAsync(at);

        first.Ambiguous.Should().Be(1);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Pending, "an unknown outcome is never reported as released or refused");

        await Service().SweepAsync(at.AddMinutes(1));
        _azoa.Offers.Should().HaveCount(1, "the claim lease fences an in-flight attempt");

        await Service().SweepAsync(at + ReleaseMandateService.ClaimLease + TimeSpan.FromMinutes(1));
        _azoa.Offers.Should().HaveCount(2);
        _azoa.Offers[1].Should().Be(_azoa.Offers[0], "the retry resends the same request id and bytes");
        _azoa.Mandates.Should().ContainSingle();
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task LostAcceptResponseIsAdoptedNotOfferedAgain()
    {
        _azoa.TimeOutNextAccept = true;
        var at = Window.AddMinutes(1);
        await Service().SweepAsync(at);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Pending);

        await Service().SweepAsync(at + ReleaseMandateService.ClaimLease + TimeSpan.FromMinutes(1));

        _azoa.Offers.Should().ContainSingle();
        _azoa.Mandates.Should().ContainSingle();
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task DefiniteRefusalIsRecordedOnce()
    {
        _azoa.RefuseOffers = true;
        var at = Window.AddMinutes(1);
        var sweep = await Service().SweepAsync(at);

        sweep.Refused.Should().Be(1);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Refused);
        _azoa.Mandates.Should().BeEmpty();

        var callsAfterRefusal = _azoa.Calls.Count;
        await Service().SweepAsync(at.AddDays(1));
        _azoa.Calls.Should().HaveCount(callsAfterRefusal, "a refused window is not retried until an operator re-arms it");
    }

    [PostgresFact]
    public async Task NodeWithoutLiabilityTermsSendsNoOfferAndHandsTheClaimBack()
    {
        _azoa.ExposeHoldTerms = false;
        var sweep = await Service().SweepAsync(Window.AddMinutes(1));

        sweep.NotReady.Should().Be(1);
        _azoa.Offers.Should().BeEmpty();
        (await StateAsync()).Should().Be(AzoaHoldStates.Held);
    }

    [PostgresFact]
    public async Task TwoWorkersRacingCreateOneMandate()
    {
        var reads = new ClaimReadBarrier();
        var at = Window.AddMinutes(1);
        await using var first = NewContext(reads.First);
        await using var second = NewContext(reads.Second);

        await Task.WhenAll(
            Task.Run(() => Service(context: first).SweepAsync(at)),
            Task.Run(() => Service(context: second).SweepAsync(at)));

        _azoa.Offers.Should().ContainSingle();
        _azoa.Mandates.Should().ContainSingle();
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public void ContainerResolvesTheServiceSwitchedOffWithNoWorker()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Azoa:BaseUrl"] = "https://azoa.invalid",
            ["Azoa:ValueApiKey"] = "test-value-key",
        }).Build();
        var services = new ServiceCollection().AddLogging().AddApplication();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(Options.Create(new AzoaSettings()));
        services.AddScoped(_ => NewContext());
        services.AddAzoaReleaseMandates(configuration);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var capability = scope.ServiceProvider.GetRequiredService<IReleaseMandateService>().Capability;

        capability.Should().Be(new ReleaseMandateCapability(false, true, $"{ReleaseMandateSwitch.Key} is off."));
        capability.Available.Should().BeFalse();
        services.Should().NotContain(descriptor => descriptor.ServiceType == typeof(IHostedService));
    }

    [PostgresFact]
    public async Task UnreleasableRowsAtTheHeadDoNotStarveAMaturedRow()
    {
        await using (var db = NewContext())
        {
            db.Projects.Add(new Project { id = "funding-project", slug = "funding-project", title = "Funding project", createdById = "owner", createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow });
            db.ProjectTokenConfigs.Add(new ProjectTokenConfig { id = "funding", projectId = "funding-project", unitName = "Units",
                gateStatus = ProjectGateStatus.FUNDING, createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow });
            for (var index = 0; index < 50; index++)
                db.TokenAllocations.Add(Allocation($"gated-{index:D2}", Window.AddDays(-10), "funding"));
            for (var index = 0; index < 50; index++)
                db.TokenAllocations.Add(Allocation($"future-{index:D2}", Window.AddDays(30)));
            await db.SaveChangesAsync();
        }

        await Service(pageSize: 10, maximumPerRun: 10).SweepAsync(Window.AddMinutes(1));

        _azoa.Offers.Should().ContainSingle();
        (await StateAsync("alloc-1")).Should().Be(ReleaseMandateStates.Active);
        (await StateAsync("gated-00")).Should().Be(AzoaHoldStates.Held);
    }

    [PostgresFact]
    public async Task CandidateListExcludesImmatureAndBackedOffRows()
    {
        var store = new EfReleaseMandateStore(NewContext(), Options.Create(new AzoaSettings()));
        (await store.ListCandidatesAsync(Window.AddMinutes(-1), ReleaseMandateService.ClaimLease, null, 10))
            .Should().BeEmpty("the window has not matured");

        await Service().SweepAsync(Window.AddMinutes(1));
        await using (var db = NewContext())
            await db.TokenAllocations.ExecuteUpdateAsync(set => set.SetProperty(row => row.workerHoldState, ReleaseMandateStates.Pending));

        (await store.ListCandidatesAsync(Window.AddMinutes(2), ReleaseMandateService.ClaimLease, null, 10))
            .Should().BeEmpty("a claimed row backs off for one lease");
        (await store.ListCandidatesAsync(Window.AddMinutes(7), ReleaseMandateService.ClaimLease, null, 10))
            .Should().ContainSingle().Which.AllocationId.Should().Be("alloc-1");
    }

    [PostgresFact]
    public async Task RefusedRowsLeaveTheQueueAndALaterRowIsReleased()
    {
        await using (var db = NewContext())
        {
            for (var index = 0; index < 3; index++)
            {
                db.TokenAllocations.Add(Allocation($"refused-{index}", Window.AddDays(-3 + index)));
                _azoa.RefusedWindows.Add(Window.AddDays(-3 + index));
            }
            await db.SaveChangesAsync();
        }

        await Service(pageSize: 2, maximumPerRun: 2).SweepAsync(Window.AddMinutes(1));
        await Service(pageSize: 2, maximumPerRun: 2).SweepAsync(Window.AddMinutes(2));
        await Service(pageSize: 2, maximumPerRun: 2).SweepAsync(Window.AddDays(1));

        (await StateAsync("alloc-1")).Should().Be(ReleaseMandateStates.Active);
        foreach (var index in Enumerable.Range(0, 3))
            (await StateAsync($"refused-{index}")).Should().Be(ReleaseMandateStates.Refused);
        _azoa.Offers.Should().HaveCount(4, "each refused window is offered exactly once");
    }

    [PostgresFact]
    public async Task AmbiguousRowIsRetriedAfterBackoffWithoutBlockingOthers()
    {
        await using (var db = NewContext())
        {
            db.TokenAllocations.Add(Allocation("stuck", Window.AddDays(-1)));
            await db.SaveChangesAsync();
        }
        _azoa.TimeOutWindows.Add(Window.AddDays(-1));

        await Service(pageSize: 1, maximumPerRun: 2).SweepAsync(Window.AddMinutes(1));
        (await StateAsync("stuck")).Should().Be(ReleaseMandateStates.Pending);
        (await StateAsync("alloc-1")).Should().Be(ReleaseMandateStates.Active);

        await Service(pageSize: 1, maximumPerRun: 2).SweepAsync(Window.AddMinutes(2));
        _azoa.Offers.Should().HaveCount(2, "the stuck row is inside its backoff");

        await Service(pageSize: 1, maximumPerRun: 2).SweepAsync(Window.AddMinutes(1) + ReleaseMandateService.ClaimLease + TimeSpan.FromMinutes(1));
        _azoa.Offers.Should().HaveCount(3, "after its backoff the stuck row is retried");
        (await StateAsync("stuck")).Should().Be(ReleaseMandateStates.Pending);
    }

    private static TokenAllocation Allocation(string id, DateTimeOffset releasesAt, string config = "config") => new()
    {
        id = id, projectTokenConfigId = config, recipientUserId = "worker", tokenAmount = 10,
        status = AllocationStatus.DISTRIBUTED, holderClass = TokenHolderClass.CONTRIBUTOR, holdChain = "Algorand",
        holdId = "award-" + id, holdState = AzoaHoldStates.ReleasedIntoHold, workerHoldId = "award-" + id + "-window",
        workerHoldState = AzoaHoldStates.Held, workerHoldReleasesAt = releasesAt.UtcDateTime,
        createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow.AddDays(-60),
    };

    private IReleaseMandateService Service(ReleaseMandateSwitch? releaseSwitch = null, ArdaNovaDbContext? context = null,
        int pageSize = 50, int maximumPerRun = 200)
    {
        var settings = Options.Create(new AzoaSettings { TenantId = Tenant.ToString(), ChainType = "Algorand" });
        var http = new HttpClient(_azoa) { BaseAddress = new Uri("https://azoa.test") };
        var terms = new ReleaseMandateTerms("ALGO", 6, "2000", "0", "0", 30);
        var client = new AzoaReleaseMandateClient(http, NullLogger<AzoaReleaseMandateClient>.Instance, settings, terms);
        return new ReleaseMandateService(releaseSwitch ?? new ReleaseMandateSwitch(true),
            new EfReleaseMandateStore(context ?? NewContext(), settings), [client], NullLogger<ReleaseMandateService>.Instance,
            pageSize, maximumPerRun);
    }

    private async Task<string?> StateAsync(string id = "alloc-1")
    {
        await using var db = NewContext();
        return (await db.TokenAllocations.AsNoTracking().SingleAsync(row => row.id == id)).workerHoldState;
    }

    private ArdaNovaDbContext NewContext(IInterceptor? interceptor = null)
    {
        var builder = new DbContextOptionsBuilder<ArdaNovaDbContext>(_options!);
        if (interceptor is not null) builder.AddInterceptors(interceptor);
        return new ArdaNovaDbContext(builder.Options);
    }

    /// <summary>
    /// Holds worker one just after its claim read until worker two has also read (or 1.5 s pass). With the
    /// row lock, worker two cannot read until one commits; without it, both read the window as Held.
    /// </summary>
    private sealed class ClaimReadBarrier
    {
        private readonly TaskCompletionSource _secondRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IInterceptor First => new Hook(async () => await Task.WhenAny(_secondRead.Task, Task.Delay(1500)));
        public IInterceptor Second => new Hook(() => { _secondRead.TrySetResult(); return Task.CompletedTask; });

        private sealed class Hook(Func<Task> afterClaimRead) : DbCommandInterceptor
        {
            public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
                DbDataReader result, CancellationToken cancellationToken = default)
            {
                var text = command.CommandText;
                if (text.Contains("FROM \"TokenAllocation\"") && !text.Contains("ORDER BY") && !text.Contains("FOR UPDATE"))
                    await afterClaimRead();
                return result;
            }
        }
    }

    /// <summary>AZOA's hold-release-mandate door and hold reads, at the HTTP edge. Idempotent by request id like the node.</summary>
    private sealed class FakeAzoa : HttpMessageHandler
    {
        public const long HoldVersion = 3;
        public readonly ConcurrentQueue<string> CallLog = new();
        public readonly List<string> Offers = [];
        public readonly ConcurrentDictionary<string, string> Mandates = new();
        private readonly ConcurrentDictionary<string, string> _offerBodies = new();
        private string? _operationId;
        public bool TimeOutNextOffer, TimeOutNextAccept, RefuseOffers, ExposeHoldTerms = true;
        public readonly HashSet<DateTimeOffset> RefusedWindows = [], TimeOutWindows = [];
        public IReadOnlyList<string> Calls => CallLog.ToList();

        public void Complete(string operationId)
        {
            _operationId = operationId;
            foreach (var key in Mandates.Keys) Mandates[key] = "Completed";
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            CallLog.Enqueue($"{request.Method} {path}");
            if (request.Method == HttpMethod.Get && path == "/api/hold-commands/reserve-assets")
                return Ok(new[] { new { asset = Asset } });
            if (request.Method == HttpMethod.Get && path.StartsWith("/api/hold-commands/liabilities/"))
                return Ok(new
                {
                    holdId = WindowHoldId, asset = Asset, quantityBaseUnits = "500", state = "Held",
                    beneficiaryUserId = WorkerAvatar, activeReleaseMandateId = (string?)null,
                    version = ExposeHoldTerms ? HoldVersion : (long?)null,
                    definitionHash = ExposeHoldTerms ? new string('d', 64) : null,
                });
            if (request.Method == HttpMethod.Get && path.StartsWith("/api/hold-release-mandates/"))
            {
                var id = path["/api/hold-release-mandates/".Length..];
                return Mandates.TryGetValue(id, out var status) ? Ok(View(id, status)) : Refuse("The original release mandate is unavailable.");
            }
            if (request.Method == HttpMethod.Post && path == "/api/hold-release-mandates/offers")
            {
                lock (Offers) Offers.Add(body!);
                var notBefore = JsonDocument.Parse(body!).RootElement.GetProperty("terms").GetProperty("notBefore").GetDateTimeOffset();
                if (TimeOutWindows.Contains(notBefore)) throw new TaskCanceledException("timeout");
                if (RefusedWindows.Contains(notBefore)) return Refuse("The original owned custody liability or beneficiary changed.");
                if (RefuseOffers) return Refuse("The original owned custody liability or beneficiary changed.");
                var requestId = JsonDocument.Parse(body!).RootElement.GetProperty("requestId").GetGuid();
                var id = NodeMandateId(requestId);
                if (_offerBodies.GetOrAdd(id, body!) != body) return Refuse("This original mandate request has different immutable terms.");
                if (TimeOutNextOffer) { TimeOutNextOffer = false; throw new TaskCanceledException("timeout"); }
                return Ok(new { id, requestHash = "hash-" + id });
            }
            if (request.Method == HttpMethod.Post && path == "/api/hold-release-mandates/accept")
            {
                var accept = JsonDocument.Parse(body!).RootElement;
                var id = accept.GetProperty("offerId").GetString()!;
                if (!_offerBodies.ContainsKey(id) || accept.GetProperty("requestHash").GetString() != "hash-" + id)
                    return Refuse("The exact mandate disclosure or current owner authority changed.");
                var status = Mandates.GetOrAdd(id, "Active");
                if (TimeOutNextAccept) { TimeOutNextAccept = false; throw new TaskCanceledException("timeout"); }
                return Ok(View(id, status));
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static readonly object Asset = new
        {
            chainType = "Algorand", network = "Testnet", protocolIdentity = "algorand-asa-v1", assetId = "123456", holdingAddress = "HOLDINGADDRESS",
        };

        private object View(string id, string status) => new
        {
            id, version = 1, status, operationId = status == "Completed" ? _operationId : null, detail = (string?)null,
        };

        // Node HoldReleaseMandateIdentity.Id, written out literally: canonical JSON, ordinal keys, SHA-256 lowercase hex.
        private static string NodeMandateId(Guid requestId)
            => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{{\"Actor\":\"{Tenant:D}\",\"Domain\":\"hold-release-mandate-v1\",\"Request\":\"{requestId:D}\",\"Tenant\":null}}")));

        private static HttpResponseMessage Ok(object result)
            => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { isError = false, result }), Encoding.UTF8, "application/json") };

        private static HttpResponseMessage Refuse(string message)
            => new(HttpStatusCode.BadRequest) { Content = new StringContent(JsonSerializer.Serialize(new { isError = true, message }), Encoding.UTF8, "application/json") };
    }
}
