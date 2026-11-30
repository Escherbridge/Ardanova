namespace ArdaNova.Application.Tests.Flows;

using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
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
    private static readonly TimeSpan AfterLease = ReleaseMandateService.ClaimLease + TimeSpan.FromMinutes(1);

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _source;
    private readonly ManualClock _clock = new();
    private readonly FakeAzoa _azoa;

    public ReleaseMandateFlowTests() => _azoa = new FakeAzoa(_clock);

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
        db.TokenAllocations.Add(Allocation("alloc-1", Window));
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
        _azoa.Mandates.Should().ContainSingle().Which.Value.Status.Should().Be("Active");
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active, "an accepted mandate is not yet a release");

        var offer = JsonDocument.Parse(_azoa.Offers[0]).RootElement;
        offer.GetProperty("terms").GetProperty("notBefore").GetDateTimeOffset().Should().Be(Window);
        offer.GetProperty("terms").GetProperty("recipient").GetProperty("id").GetGuid().Should().Be(WorkerWallet);
        offer.GetProperty("terms").GetProperty("recipient").GetProperty("ownerUserId").GetGuid().Should().Be(WorkerAvatar);
        offer.GetProperty("holdVersion").GetInt64().Should().Be(FakeAzoa.HoldVersion);

        await Service().SweepAsync(at.AddMinutes(1));
        _azoa.Complete("operation-1");
        await Service().SweepAsync(at + AfterLease);

        (await StateAsync()).Should().Be(ReleaseMandateStates.Released);
        await using var db = NewContext();
        (await db.TokenAllocations.SingleAsync(row => row.id == "alloc-1")).holdSyncedAt.Should().Be((at + AfterLease).UtcDateTime);
        _azoa.Offers.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task TimeoutStaysInProgressAndTheRetrySendsTheSameKeyAndBytes()
    {
        _azoa.TimeOutNextOffer = true;
        var at = Window.AddMinutes(1);
        (await Service().SweepAsync(at)).Ambiguous.Should().Be(1);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Pending, "an unknown outcome is never reported as released");

        await Service().SweepAsync(at.AddMinutes(1));
        _azoa.Offers.Should().HaveCount(1, "the claim lease fences an in-flight attempt");

        await Service().SweepAsync(at + AfterLease);
        _azoa.Offers.Should().HaveCount(2);
        _azoa.Offers[1].Should().Be(_azoa.Offers[0], "a retry in the same expiry period resends the same request id and bytes");
        _azoa.Mandates.Should().ContainSingle();
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task LostAcceptResponseIsAdoptedFromAzoasListNotOfferedAgain()
    {
        _azoa.TimeOutNextAccept = true;
        var at = Window.AddMinutes(1);
        await Service().SweepAsync(at);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Pending);

        await Service().SweepAsync(at + AfterLease);

        _azoa.Offers.Should().ContainSingle();
        _azoa.Mandates.Should().ContainSingle();
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData("TERMS_CHANGED")]
    [InlineData("HOLD_BUSY")]
    [InlineData("QUOTE_UNAVAILABLE")]
    [InlineData("AUTHORITY_MISSING")]
    public async Task TransientBadRequestStaysRetryableAndIsReleasedOnALaterSweep(string? code)
    {
        _azoa.RefuseNextOffer = (code, "The original owned custody liability or beneficiary changed.");
        var at = Window.AddMinutes(1);
        var first = await Service().SweepAsync(at);

        first.NotReady.Should().Be(1);
        (await StateAsync()).Should().Be(AzoaHoldStates.Held, "a 400 is not a refusal");

        await Service().SweepAsync(at.AddMinutes(1));
        _azoa.Offers.Should().HaveCount(1, "the row backs off for one lease");

        await Service().SweepAsync(at + AfterLease);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
        _azoa.Mandates.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task MandateRevokedInAnEarlierPeriodIsNeverReOffered()
    {
        var at = Window.AddMinutes(1);
        await Service().SweepAsync(at);
        _azoa.SetStatus("Revoked");

        await Service().SweepAsync(Window.AddDays(31));
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);

        (await Service().RearmAsync("alloc-1", [_azoa.Mandates.Keys.Single()]))
            .Should().Be(new ReleaseMandateRearm(false, ReleaseMandateRearm.AcknowledgementNeedsSchema));
        (await Service().RearmAsync("alloc-1")).Rearmed.Should().BeTrue();

        // A later period, a re-armed row, and still no new request past the revocation.
        await Service().SweepAsync(Window.AddDays(61));
        _azoa.Offers.Should().ContainSingle();
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
    }

    [PostgresFact]
    public async Task CancelledMandateInTheCurrentPeriodNeedsReview()
    {
        var at = Window.AddMinutes(1);
        await Service().SweepAsync(at);
        _azoa.SetStatus("Cancelled");

        await Service().SweepAsync(at + AfterLease);

        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
        _azoa.Offers.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task ExpiredMandateIsReOfferedInTheNextPeriod()
    {
        await Service().SweepAsync(Window.AddMinutes(1));
        _azoa.SetStatus("Expired");

        await Service().SweepAsync(Window.AddDays(31));

        _azoa.Offers.Should().HaveCount(2);
        JsonDocument.Parse(_azoa.Offers[1]).RootElement.GetProperty("requestId").GetGuid()
            .Should().NotBe(JsonDocument.Parse(_azoa.Offers[0]).RootElement.GetProperty("requestId").GetGuid());
        _azoa.Mandates.Values.Count(mandate => mandate.Status == "Active").Should().Be(1);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task OldMaturedWindowIsNotOfferedAlreadyExpired()
    {
        var now = Window.AddDays(100);
        await Service().SweepAsync(now);

        var expiresAt = JsonDocument.Parse(_azoa.Offers.Single()).RootElement.GetProperty("terms").GetProperty("expiresAt").GetDateTimeOffset();
        expiresAt.Should().BeAfter(now.AddDays(1));
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task LongSweepGivesLateClaimsAFullLease()
    {
        await AddAsync(Allocation("alloc-2", Window.AddMinutes(5)));
        _azoa.AdvanceClockOnFirstOffer = TimeSpan.FromMinutes(20);
        var start = Window.AddMinutes(10);

        (await Service().SweepAsync(start)).Claimed.Should().Be(2);
        var second = await Service().SweepAsync(start + ReleaseMandateService.ClaimLease + TimeSpan.FromMinutes(1));

        second.Claimed.Should().Be(0, "every row was stamped when it was actually claimed");
    }

    [PostgresFact]
    public async Task MandateIdComesFromAzoaNotFromALocalPrediction()
    {
        var at = Window.AddMinutes(1);
        await Service().SweepAsync(at);
        _azoa.Complete("operation-9");
        await Service().SweepAsync(at + AfterLease);

        _azoa.Mandates.Keys.Should().ContainSingle().Which.Should().StartWith("node-assigned-");
        (await StateAsync()).Should().Be(ReleaseMandateStates.Released);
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
        (await store.ListCandidatesAsync(Window.AddMinutes(1) + AfterLease, ReleaseMandateService.ClaimLease, null, 10))
            .Should().ContainSingle().Which.AllocationId.Should().Be("alloc-1");
    }

    [PostgresFact]
    public async Task ConflictingRowsGoToReviewLeaveTheQueueAndALaterRowIsReleased()
    {
        for (var index = 0; index < 3; index++)
        {
            await AddAsync(Allocation($"conflict-{index}", Window.AddDays(-3 + index)));
            _azoa.ConflictWindows.Add(Window.AddDays(-3 + index));
        }

        await Service(pageSize: 2, maximumPerRun: 2).SweepAsync(Window.AddMinutes(1));
        await Service(pageSize: 2, maximumPerRun: 2).SweepAsync(Window.AddMinutes(2));
        await Service(pageSize: 2, maximumPerRun: 2).SweepAsync(Window.AddDays(1));

        (await StateAsync("alloc-1")).Should().Be(ReleaseMandateStates.Active);
        foreach (var index in Enumerable.Range(0, 3))
            (await StateAsync($"conflict-{index}")).Should().Be(ReleaseMandateStates.NeedsReview);
        _azoa.Offers.Should().HaveCount(4, "each conflicting window is offered exactly once");
    }

    [PostgresFact]
    public async Task AmbiguousRowIsRetriedAfterBackoffWithoutBlockingOthers()
    {
        await AddAsync(Allocation("stuck", Window.AddDays(-1)));
        _azoa.TimeOutWindows.Add(Window.AddDays(-1));

        await Service(pageSize: 1, maximumPerRun: 2).SweepAsync(Window.AddMinutes(1));
        (await StateAsync("stuck")).Should().Be(ReleaseMandateStates.Pending);
        (await StateAsync("alloc-1")).Should().Be(ReleaseMandateStates.Active);

        await Service(pageSize: 1, maximumPerRun: 2).SweepAsync(Window.AddMinutes(2));
        _azoa.Offers.Should().HaveCount(2, "the stuck row is inside its backoff");

        await Service(pageSize: 1, maximumPerRun: 2).SweepAsync(Window.AddMinutes(1) + AfterLease);
        _azoa.Offers.Should().HaveCount(3, "after its backoff the stuck row is retried");
        (await StateAsync("stuck")).Should().Be(ReleaseMandateStates.Pending);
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

    private static TokenAllocation Allocation(string id, DateTimeOffset releasesAt, string config = "config") => new()
    {
        id = id, projectTokenConfigId = config, recipientUserId = "worker", tokenAmount = 10,
        status = AllocationStatus.DISTRIBUTED, holderClass = TokenHolderClass.CONTRIBUTOR, holdChain = "Algorand",
        holdId = "award-" + id, holdState = AzoaHoldStates.ReleasedIntoHold, workerHoldId = "award-" + id + "-window",
        workerHoldState = AzoaHoldStates.Held, workerHoldReleasesAt = releasesAt.UtcDateTime,
        createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow.AddDays(-60),
    };

    private async Task AddAsync(TokenAllocation allocation)
    {
        await using var db = NewContext();
        db.TokenAllocations.Add(allocation);
        await db.SaveChangesAsync();
    }

    private ReleaseMandateService Service(ReleaseMandateSwitch? releaseSwitch = null, ArdaNovaDbContext? context = null,
        int pageSize = 50, int maximumPerRun = 200)
    {
        var settings = Options.Create(new AzoaSettings { TenantId = Tenant.ToString(), ChainType = "Algorand" });
        var http = new HttpClient(_azoa) { BaseAddress = new Uri("https://azoa.test") };
        var terms = new ReleaseMandateTerms("ALGO", 6, "2000", "0", "0", 30);
        var client = new AzoaReleaseMandateClient(http, NullLogger<AzoaReleaseMandateClient>.Instance, settings, terms);
        return new ReleaseMandateService(releaseSwitch ?? new ReleaseMandateSwitch(true),
            new EfReleaseMandateStore(context ?? NewContext(), settings), [client], NullLogger<ReleaseMandateService>.Instance,
            _clock, pageSize, maximumPerRun);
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

    /// <summary>A clock the fake node can move forward mid-sweep.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.Parse("2026-12-01T00:00:00Z");
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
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

    private sealed record FakeMandate(string RecordId, DateTimeOffset NotBefore, DateTimeOffset ExpiresAt)
    {
        public string Status { get; set; } = "Active";
        public string? OperationId { get; set; }
    }

    /// <summary>
    /// AZOA's hold-release-mandate door and hold reads at the HTTP edge. Idempotent by request id like the node;
    /// mandate ids are node-assigned and unpredictable, as a tenant-bearing credential would make them.
    /// </summary>
    private sealed class FakeAzoa(ManualClock clock) : HttpMessageHandler
    {
        public const long HoldVersion = 3;
        private readonly ConcurrentQueue<string> _calls = new();
        public readonly List<string> Offers = [];
        public readonly ConcurrentDictionary<string, FakeMandate> Mandates = new();
        private readonly ConcurrentDictionary<Guid, (string Id, string Body)> _offers = new();
        public bool TimeOutNextOffer, TimeOutNextAccept, ExposeHoldTerms = true;
        public (string? Code, string Message)? RefuseNextOffer;
        public TimeSpan? AdvanceClockOnFirstOffer;
        public readonly HashSet<DateTimeOffset> ConflictWindows = [], TimeOutWindows = [];
        public IReadOnlyList<string> Calls => _calls.ToList();

        public void Complete(string operationId)
        {
            foreach (var mandate in Mandates.Values) { mandate.Status = "Completed"; mandate.OperationId = operationId; }
        }

        public void SetStatus(string status)
        {
            foreach (var mandate in Mandates.Values) mandate.Status = status;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            _calls.Enqueue($"{request.Method} {request.RequestUri.PathAndQuery}");
            if (request.Method == HttpMethod.Get && path == "/api/hold-commands/reserve-assets")
                return Ok(new[] { new { asset = Asset } });
            if (request.Method == HttpMethod.Get && path.StartsWith("/api/hold-commands/liabilities/"))
                return Ok(new
                {
                    holdId = "window", asset = Asset, quantityBaseUnits = "10", state = "Held",
                    beneficiaryUserId = WorkerAvatar, activeReleaseMandateId = (string?)null,
                    version = ExposeHoldTerms ? HoldVersion : (long?)null,
                    definitionHash = ExposeHoldTerms ? new string('d', 64) : null,
                });
            if (request.Method == HttpMethod.Get && path == "/api/hold-release-mandates")
                return Ok(new { items = Mandates.Select(pair => View(pair.Key, pair.Value)).ToArray(), nextOffset = (int?)null });
            if (request.Method == HttpMethod.Post && path == "/api/hold-release-mandates/offers")
            {
                lock (Offers) Offers.Add(body!);
                var root = JsonDocument.Parse(body!).RootElement;
                var terms = root.GetProperty("terms");
                var notBefore = terms.GetProperty("notBefore").GetDateTimeOffset();
                if (AdvanceClockOnFirstOffer is { } advance) { AdvanceClockOnFirstOffer = null; clock.Advance(advance); }
                if (RefuseNextOffer is { } refusal) { RefuseNextOffer = null; return Refuse(refusal.Code, refusal.Message); }
                if (TimeOutWindows.Contains(notBefore)) throw new TaskCanceledException("timeout");
                if (ConflictWindows.Contains(notBefore)) return Refuse("IMMUTABLE_CONFLICT", "This original mandate request has different immutable terms.");
                var requestId = root.GetProperty("requestId").GetGuid();
                var offer = _offers.GetOrAdd(requestId, _ => ("node-assigned-" + Guid.NewGuid().ToString("N"), body!));
                if (offer.Body != body) return Refuse("IMMUTABLE_CONFLICT", "This original mandate request has different immutable terms.");
                if (TimeOutNextOffer) { TimeOutNextOffer = false; throw new TaskCanceledException("timeout"); }
                return Ok(new { id = offer.Id, requestHash = "hash-" + offer.Id });
            }
            if (request.Method == HttpMethod.Post && path == "/api/hold-release-mandates/accept")
            {
                var accept = JsonDocument.Parse(body!).RootElement;
                var id = accept.GetProperty("offerId").GetString()!;
                var offer = _offers.Values.SingleOrDefault(item => item.Id == id);
                if (offer.Id is null || accept.GetProperty("requestHash").GetString() != "hash-" + id)
                    return Refuse(null, "The exact mandate disclosure or current owner authority changed.");
                var terms = JsonDocument.Parse(offer.Body).RootElement.GetProperty("terms");
                var mandate = Mandates.GetOrAdd(id, _ => new FakeMandate(terms.GetProperty("holdRecordId").GetString()!,
                    terms.GetProperty("notBefore").GetDateTimeOffset(), terms.GetProperty("expiresAt").GetDateTimeOffset()));
                if (TimeOutNextAccept) { TimeOutNextAccept = false; throw new TaskCanceledException("timeout"); }
                return Ok(View(id, mandate));
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static readonly object Asset = new
        {
            chainType = "Algorand", network = "Testnet", protocolIdentity = "algorand-asa-v1", assetId = "123456", holdingAddress = "HOLDINGADDRESS",
        };

        private static object View(string id, FakeMandate mandate) => new
        {
            id, version = 1, status = mandate.Status,
            terms = new { holdRecordId = mandate.RecordId, notBefore = mandate.NotBefore, expiresAt = mandate.ExpiresAt },
            operationId = mandate.OperationId, detail = (string?)null,
        };

        private static HttpResponseMessage Ok(object result)
            => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { isError = false, result }), Encoding.UTF8, "application/json") };

        private static HttpResponseMessage Refuse(string? code, string message)
            => new(HttpStatusCode.BadRequest) { Content = new StringContent(JsonSerializer.Serialize(new { isError = true, code, message }), Encoding.UTF8, "application/json") };
    }
}
