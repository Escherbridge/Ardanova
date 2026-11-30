namespace ArdaNova.Application.Tests.Flows;

using System.Net;
using System.Text;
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
/// The per-row value-key guard: a settlement is stamped with the key in use before it is sent, and a different
/// key can neither send nor read it. Real outbox store, guard and gateway on a throwaway Postgres database;
/// only the node's HTTP edge and its account-readiness read are faked. See Outbox/AGENTS.md §Value-key guard.
/// </summary>
/// <remarks>Needs <c>ARDANOVA_TEST_POSTGRES</c>; without it every database test reports SKIPPED via <see cref="PostgresFactAttribute"/>.</remarks>
[Trait("Category", "Database")]
public sealed class KeyRotationGuardFlowTests : IAsyncLifetime
{
    private const string SettlementId = "settlement-krg";
    private const string OutboxId = "outbox-krg";
    private const string IdempotencyKey = "avatar-krg:funding-intent:intent-krg";
    private const string ReceiptPath = "/api/exchange/receipt/" + IdempotencyKey;
    private const string OldKey = ValueKeyFixture.ValueApiKey;
    private const string NewKey = "rotated-value-key-bbbbbbbbbbbbbbbbbbbbbbbb";

    private static readonly string OldFingerprint = AzoaValueKeyFingerprint.Of(OldKey);
    private static readonly string NewFingerprint = AzoaValueKeyFingerprint.Of(NewKey);
    private static readonly Guid AvatarId = Guid.Parse("6f1d7c1e-2c55-4c2a-9a5e-0f6f2b1d3a22");
    private static readonly string ExchangePath = "/api/exchange/" + AvatarId.ToString("D");

    private readonly FakeNode _node = new();
    private readonly RecordingAlerts _alerts = new();
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        // Only reached when PostgresFact did not skip, so the server is configured.
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_krg_" + Guid.NewGuid().ToString("N")[..12],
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
            // One throwaway database per test, by design; EF's "many service providers" heuristic is a false positive here.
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

    // --- Flows -------------------------------------------------------------------------------

    [PostgresFact]
    public async Task ARowIsStampedThenSentAndCompletedUnderTheSameKey()
    {
        await SeedAsync();
        _node.OnExchange(HttpStatusCode.OK, AcceptedReceipt(Guid.NewGuid()));

        (await DispatchAsync(OldKey)).Outcome.Should().Be(EconomicOutboxRecordedOutcome.Accepted);

        var settlement = await SettlementAsync();
        settlement.valueKeyFingerprint.Should().Be(OldFingerprint, "the first claim stamps the key the send runs under");
        settlement.sendStartedAt.Should().NotBeNull("the send phase is recorded before the outbound call");
        settlement.status.Should().Be(EconomicSettlementStatus.SUBMITTED);
        (await OutboxAsync()).valueKeyFingerprint.Should().Be(OldFingerprint);
        _node.Exchanges.Should().HaveCount(1);
        (await BlockedAsync(OldKey)).Total.Should().Be(0);
    }

    [PostgresFact]
    public async Task TheRequestPathsReleaseStampsTheRowBeforeAnySendCanStart()
    {
        await SeedAsync(status: EconomicSettlementStatus.AUTHORIZED, outboxStatus: EconomicOutboxStatus.PENDING);
        await using (var context = NewContext())
            (await new EconomicOutboxLeaseStore(context, new AzoaValueKeyIdentity(OldKey))
                .TryReleaseForDispatchAsync(SettlementId, DateTime.UtcNow)).Should().BeTrue();

        var released = await SettlementAsync();
        released.valueKeyFingerprint.Should().Be(OldFingerprint);
        released.sendStartedAt.Should().NotBeNull();
        (await OutboxAsync()).valueKeyFingerprint.Should().Be(OldFingerprint);

        // The key is rotated before the worker picks the row up: it is refused, not sent.
        (await DispatchAsync(NewKey)).Outcome.Should().Be(EconomicOutboxRecordedOutcome.Retry);
        _node.Requests.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task AKeyChangedBetweenStampAndSend_SendsNothingBlocksTheRowAndCountsIt()
    {
        await SeedAsync(stamp: OldFingerprint, submittedAt: DateTime.UtcNow.AddMinutes(-2));

        var run = await DispatchAsync(NewKey);

        run.Outcome.Should().Be(EconomicOutboxRecordedOutcome.Retry);
        _node.Requests.Should().BeEmpty("a row stamped under another key is neither sent nor read");
        var outbox = await OutboxAsync();
        outbox.status.Should().Be(EconomicOutboxStatus.PENDING);
        outbox.failureCode.Should().Be(EconomicSettlementFailureCodes.ValueKeyMismatch);
        outbox.attemptCount.Should().Be(0, "a block sends and reads nothing, so it spends no attempt");
        outbox.availableAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(30), "re-checked hourly, not hot");
        var settlement = await SettlementAsync();
        settlement.status.Should().Be(EconomicSettlementStatus.PENDING_DISPATCH);
        settlement.valueKeyFingerprint.Should().Be(OldFingerprint, "the stamp is never rewritten by a different key");
        settlement.failureCode.Should().Be(EconomicSettlementFailureCodes.ValueKeyMismatch);
        _alerts.Raised.Should().ContainSingle(alert =>
            alert.AlertCode == EconomicOperatorAlertCodes.ValueKeyBlocked && alert.Severity == OperatorAlertSeverity.Critical);

        (await BlockedAsync(NewKey)).Should().Be(new ValueKeyBlockedRows(1, 0));
        (await BlockedAsync(OldKey)).Total.Should().Be(0, "the same row is not blocked for the key that stamped it");
    }

    [PostgresFact]
    public async Task RestoringTheOldKeyLetsTheBlockedRowCompleteUnderItsOwnKey()
    {
        await SeedAsync(stamp: OldFingerprint, submittedAt: DateTime.UtcNow.AddMinutes(-2));
        await DispatchAsync(NewKey);
        _node.Exchanges.Should().BeEmpty();
        await MakeDueAsync();
        _node.OnExchange(HttpStatusCode.OK, AcceptedReceipt(Guid.NewGuid()));

        (await DispatchAsync(OldKey)).Outcome.Should().Be(EconomicOutboxRecordedOutcome.Accepted);

        var settlement = await SettlementAsync();
        settlement.status.Should().Be(EconomicSettlementStatus.SUBMITTED);
        settlement.valueKeyFingerprint.Should().Be(OldFingerprint);
        _node.Exchanges.Should().ContainSingle().Which.IdempotencyKey.Should().Be(IdempotencyKey);
        (await BlockedAsync(OldKey)).Total.Should().Be(0);
    }

    [PostgresFact]
    public async Task ANodeNotFoundUnderARotatedKeyIsNeverReadAsProofOfAbsence()
    {
        // Stamped under the old key and ambiguous: the receipt belongs to the old key; the new key would read NOT_FOUND.
        await SeedAsync(
            status: EconomicSettlementStatus.AWAITING_RECONCILIATION,
            outboxStatus: EconomicOutboxStatus.AWAITING_RECONCILIATION,
            stamp: OldFingerprint,
            submittedAt: DateTime.UtcNow.AddHours(-3),
            lastAttemptAt: DateTime.UtcNow.AddHours(-3),
            attempts: 1);
        _node.OnReceipt(HttpStatusCode.NotFound, NodeFailure("NOT_FOUND"));

        var run = await ReconcileAsync(NewKey);

        run.Outcome.Should().Be(EconomicOutboxRecordedOutcome.Retry);
        _node.Requests.Should().BeEmpty("the receipt read itself is refused, so no NOT_FOUND can be believed");
        var settlement = await SettlementAsync();
        settlement.status.Should().Be(EconomicSettlementStatus.AWAITING_RECONCILIATION, "never reopened or closed by a foreign key");
        settlement.failureCode.Should().Be(EconomicSettlementFailureCodes.ValueKeyMismatch);
        (await OutboxAsync()).attemptCount.Should().Be(1);
    }

    [PostgresFact]
    public async Task ALegacyInFlightRowWithNoStampIsBlockedNotAdoptedByWhateverKeyRuns()
    {
        // Released by the request path before stamping existed: a send may have happened, under a key nobody recorded.
        await SeedAsync(stamp: null, submittedAt: DateTime.UtcNow.AddMinutes(-2));

        (await DispatchAsync(OldKey)).Outcome.Should().Be(EconomicOutboxRecordedOutcome.Retry);

        _node.Requests.Should().BeEmpty();
        var settlement = await SettlementAsync();
        settlement.valueKeyFingerprint.Should().BeNull("a claim must not invent the history of a row that was already in flight");
        settlement.failureCode.Should().Be(EconomicSettlementFailureCodes.ValueKeyUnproven);
        (await BlockedAsync(OldKey)).Should().Be(new ValueKeyBlockedRows(0, 1));
    }

    [PostgresFact]
    public async Task ALegacyAmbiguousRowIsNotReadUnderTheRunningKeyEither()
    {
        await SeedAsync(
            status: EconomicSettlementStatus.AWAITING_RECONCILIATION,
            outboxStatus: EconomicOutboxStatus.AWAITING_RECONCILIATION,
            stamp: null,
            submittedAt: DateTime.UtcNow.AddHours(-3),
            lastAttemptAt: DateTime.UtcNow.AddHours(-3),
            attempts: 1);
        _node.OnReceipt(HttpStatusCode.NotFound, NodeFailure("NOT_FOUND"));

        (await ReconcileAsync(OldKey)).Outcome.Should().Be(EconomicOutboxRecordedOutcome.Retry);

        _node.Requests.Should().BeEmpty();
        (await SettlementAsync()).status.Should().Be(EconomicSettlementStatus.AWAITING_RECONCILIATION);
        (await BlockedAsync(OldKey)).Should().Be(new ValueKeyBlockedRows(0, 1));
    }

    [PostgresFact]
    public async Task ACrashAfterTheSendIsRecordedButBeforeTheCall_RetriesUnderTheSameKeyAndNeverRecordsAnAmbiguousOutcomeAsDefinite()
    {
        await SeedAsync();
        // A worker claims (stamp and sendStartedAt are durable) and dies before it can call the node.
        await using (var crashed = NewContext())
        {
            var abandoned = await new EconomicOutboxLeaseStore(crashed, new AzoaValueKeyIdentity(OldKey))
                .TryClaimAsync(EconomicOutboxClaimKind.Dispatch, DateTime.UtcNow, TimeSpan.FromMinutes(5));
            abandoned.Should().NotBeNull();
        }

        var claimed = await SettlementAsync();
        claimed.valueKeyFingerprint.Should().Be(OldFingerprint);
        claimed.sendStartedAt.Should().NotBeNull();
        _node.Requests.Should().BeEmpty();

        // The takeover cannot tell whether the dead worker sent, and the node now times out too.
        await MakeDueAsync(expireLease: true);
        _node.OnExchange(HttpStatusCode.GatewayTimeout, NodeFailure("TIMEOUT"));
        (await DispatchAsync(OldKey)).Outcome.Should().Be(EconomicOutboxRecordedOutcome.Unknown);

        var ambiguous = await SettlementAsync();
        ambiguous.status.Should().Be(EconomicSettlementStatus.AWAITING_RECONCILIATION);
        ambiguous.azoaOperationId.Should().BeNull("an unread answer is never recorded as an operation");
        ambiguous.submittedAt.Should().NotBeNull("the takeover keeps the unanswered-send stamp the NOT_FOUND proof is measured from");

        // A later read finds the exchange the node did admit: adopted under the same key, once.
        await MakeDueAsync();
        _node.OnReceipt(HttpStatusCode.OK, AcceptedReceipt(Guid.NewGuid()));
        (await ReconcileAsync(OldKey)).Outcome.Should().Be(EconomicOutboxRecordedOutcome.Accepted);
        (await SettlementAsync()).status.Should().Be(EconomicSettlementStatus.SUBMITTED);
        _node.Exchanges.Should().ContainSingle().Which.IdempotencyKey.Should().Be(IdempotencyKey);
    }

    [PostgresFact]
    public async Task TwoKeysContendingForOneNeverTriedRow_LeaveExactlyOneKeyOwningBothStamps_AndTheOtherSendsNothing()
    {
        await SeedAsync();
        await Task.WhenAll(ClaimAsync(OldKey), ClaimAsync(NewKey));

        var settlement = await SettlementAsync();
        var outbox = await OutboxAsync();
        new[] { OldFingerprint, NewFingerprint }.Should().Contain(settlement.valueKeyFingerprint);
        outbox.valueKeyFingerprint.Should().Be(settlement.valueKeyFingerprint, "one key owns both rows");

        var loser = settlement.valueKeyFingerprint == OldFingerprint ? NewKey : OldKey;
        await MakeDueAsync(expireLease: true);
        (await DispatchAsync(loser)).Outcome.Should().Be(EconomicOutboxRecordedOutcome.Retry);
        _node.Requests.Should().BeEmpty("the key that does not own the row sends nothing");
    }

    [PostgresFact]
    public async Task AClaimUnderAnotherKeyNeverStampsTheOutboxWithItsOwnKey()
    {
        // The settlement already carries K1 (a release won the stamp) while the outbox row is still empty.
        await SeedAsync(stamp: OldFingerprint);
        await using (var context = NewContext())
            await context.EconomicOutboxes.Where(item => item.id == OutboxId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.valueKeyFingerprint, (string?)null));
        await ClaimAsync(NewKey);

        (await SettlementAsync()).valueKeyFingerprint.Should().Be(OldFingerprint);
        (await OutboxAsync()).valueKeyFingerprint.Should().Be(OldFingerprint, "the outbox stamp follows the settlement's");
        (await SettlementAsync()).sendStartedAt.Should().BeNull("a key that does not own the row records no send");
    }

    [PostgresFact]
    public async Task TheRunbooksStampBlock_StampsBothRowsTogetherForAnUnstampedOpenRow()
    {
        await SeedAsync(stamp: null, submittedAt: DateTime.UtcNow.AddMinutes(-2));

        var result = await RunRunbookStampBlockAsync("aaaaaaaaaaaa");

        result.Raised.Should().BeFalse();
        result.SettlementStamp.Should().Be("aaaaaaaaaaaa");
        result.OutboxStamp.Should().Be("aaaaaaaaaaaa", "the outbox follows the settlement in the same block");
    }

    [PostgresFact]
    public async Task TheRunbooksStampBlock_RaisesAndChangesNothing_WhenTheSettlementAlreadyCarriesAStamp()
    {
        // Settlement stamped K1, outbox still unstamped: pasting a K2 block must not split the stamps.
        await SeedAsync(stamp: OldFingerprint, submittedAt: DateTime.UtcNow.AddMinutes(-2));
        await using (var context = NewContext())
            await context.EconomicOutboxes.Where(item => item.id == OutboxId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.valueKeyFingerprint, (string?)null));

        var result = await RunRunbookStampBlockAsync("bbbbbbbbbbbb");

        result.Raised.Should().BeTrue("a settlement that already carries a stamp is never restamped");
        (await SettlementAsync()).valueKeyFingerprint.Should().Be(OldFingerprint);
        (await OutboxAsync()).valueKeyFingerprint.Should().BeNull("the outbox is not stamped when the settlement was not");
    }

    [PostgresFact]
    public async Task TheRunbooksStampBlock_NeverOverwritesAnOutboxStamp()
    {
        await SeedAsync(stamp: null, submittedAt: DateTime.UtcNow.AddMinutes(-2));
        await using (var context = NewContext())
            await context.EconomicOutboxes.Where(item => item.id == OutboxId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.valueKeyFingerprint, "cccccccccccc"));

        var result = await RunRunbookStampBlockAsync("aaaaaaaaaaaa");

        result.OutboxStamp.Should().Be("cccccccccccc", "an existing outbox stamp is never rewritten");
    }

    /// <summary>Runs the RUNBOOK's own stamp block (parsed from the file, so the two cannot drift); reads both stamps BEFORE rolling back.</summary>
    private async Task<(bool Raised, string? SettlementStamp, string? OutboxStamp)> RunRunbookStampBlockAsync(string fingerprint)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "conductor", "RUNBOOK.md")))
            directory = directory.Parent;
        var runbook = await File.ReadAllTextAsync(Path.Combine(directory!.FullName, "conductor", "RUNBOOK.md"));
        var block = System.Text.RegularExpressions.Regex.Match(
            runbook, "```sql\n(DO \\$\\$.*?\\$\\$;)\n```", System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
        block.Should().NotBeEmpty("the RUNBOOK carries the stamp block");
        var sql = block.Replace("<12 hex from the boot log>", fingerprint).Replace("<settlement id>", SettlementId);

        await using var context = NewContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        try
        {
            await context.Database.ExecuteSqlRawAsync(sql);
        }
        catch (PostgresException)
        {
            await transaction.RollbackAsync();
            return (true, null, null);
        }

        var settlementStamp = await context.EconomicSettlements.AsNoTracking()
            .Where(item => item.id == SettlementId).Select(item => item.valueKeyFingerprint).SingleAsync();
        var outboxStamp = await context.EconomicOutboxes.AsNoTracking()
            .Where(item => item.id == OutboxId).Select(item => item.valueKeyFingerprint).SingleAsync();
        await transaction.RollbackAsync();
        return (false, settlementStamp, outboxStamp);
    }

    private async Task ClaimAsync(string runningKey)
    {
        await using var context = NewContext();
        await new EconomicOutboxLeaseStore(context, new AzoaValueKeyIdentity(runningKey))
            .TryClaimAsync(EconomicOutboxClaimKind.Dispatch, DateTime.UtcNow, TimeSpan.FromMinutes(5));
    }

    // --- Harness -----------------------------------------------------------------------------

    private ArdaNovaDbContext NewContext() => new(_options!);

    private async Task<EconomicOutboxDispatchRun> DispatchAsync(string runningKey)
    {
        await using var context = NewContext();
        return await NewDispatcher(context, runningKey).DispatchOneAsync();
    }

    private async Task<EconomicOutboxDispatchRun> ReconcileAsync(string runningKey)
    {
        await using var context = NewContext();
        return await NewDispatcher(context, runningKey).ReconcileOneAsync();
    }

    private async Task<ValueKeyBlockedRows> BlockedAsync(string runningKey)
    {
        await using var context = NewContext();
        return await ValueKeyFixture.GuardFor(context, new AzoaValueKeyIdentity(runningKey)).CountBlockedAsync();
    }

    private EconomicOutboxDispatchService NewDispatcher(ArdaNovaDbContext context, string runningKey)
    {
        var identity = new AzoaValueKeyIdentity(runningKey);
        var readiness = new Mock<IAzoaValueEligibilityService>();
        readiness.Setup(service => service.RequireReadyAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AzoaCustodialAccountStatusDto>.Success(new AzoaCustodialAccountStatusDto
            {
                AvatarId = AvatarId.ToString("D"),
                WalletId = "wallet-krg",
                WalletAddress = "managed-account-address",
                IdentityReady = true,
                KycReady = true,
                KycStatus = AzoaKycStatus.Approved,
                WalletReady = true,
                Ready = true,
            }));
        var http = new HttpClient(_node) { BaseAddress = new Uri("https://node.test") };
        var exchange = new AzoaExchangeClient(
            http, NullLogger<AzoaExchangeClient>.Instance, Options.Create(new AzoaSettings()));
        var gateway = new AzoaSettlementGateway(
            exchange,
            readiness.Object,
            new AzoaSettlementGatewayCapability("node-krg", true, DateTimeOffset.UtcNow.AddDays(1)),
            TimeProvider.System,
            NullLogger<AzoaSettlementGateway>.Instance,
            ValueKeyFixture.GuardFor(context, identity));
        return new EconomicOutboxDispatchService(
            new EconomicOutboxLeaseStore(context, identity),
            gateway,
            readiness.Object,
            operatorAlerts: _alerts);
    }

    private async Task SeedAsync(
        EconomicSettlementStatus status = EconomicSettlementStatus.PENDING_DISPATCH,
        EconomicOutboxStatus outboxStatus = EconomicOutboxStatus.PENDING,
        string? stamp = null,
        DateTime? submittedAt = null,
        DateTime? lastAttemptAt = null,
        int attempts = 0)
    {
        var now = DateTime.UtcNow;
        await using var context = NewContext();
        context.Users.Add(new User { id = "user-krg", email = "krg@example.test", createdAt = now, updatedAt = now });
        context.EconomicSettlements.Add(new EconomicSettlement
        {
            id = SettlementId,
            kind = EconomicSettlementKind.TASK_REWARD,
            status = status,
            idempotencyKey = IdempotencyKey,
            beneficiaryUserId = "user-krg",
            assetCode = "PROJ",
            amount = 12.34m,
            scale = 2,
            termsSnapshot = TermsSnapshot,
            valueKeyFingerprint = stamp,
            submittedAt = submittedAt,
            version = 1,
            createdAt = now,
            updatedAt = now,
        });
        context.EconomicOutboxes.Add(new EconomicOutbox
        {
            id = OutboxId,
            settlementId = SettlementId,
            status = outboxStatus,
            payloadVersion = 1,
            attemptCount = attempts,
            availableAt = now.AddSeconds(-1),
            lastAttemptAt = lastAttemptAt,
            reconciliationRequiredAt = outboxStatus == EconomicOutboxStatus.AWAITING_RECONCILIATION ? lastAttemptAt : null,
            valueKeyFingerprint = stamp,
            createdAt = now,
            updatedAt = now,
        });
        await context.SaveChangesAsync();
    }

    /// <summary>Moves the row's clock back so the worker finds it due, optionally with its lease already dead.</summary>
    private async Task MakeDueAsync(bool expireLease = false)
    {
        var past = DateTime.UtcNow - TimeSpan.FromHours(2);
        await using var context = NewContext();
        await context.EconomicOutboxes
            .Where(item => item.id == OutboxId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.availableAt, past)
                .SetProperty(item => item.leaseExpiresAt, item => expireLease ? past : item.leaseExpiresAt));
    }

    private async Task<EconomicOutbox> OutboxAsync()
    {
        await using var context = NewContext();
        return await context.EconomicOutboxes.AsNoTracking().SingleAsync(item => item.id == OutboxId);
    }

    private async Task<EconomicSettlement> SettlementAsync()
    {
        await using var context = NewContext();
        return await context.EconomicSettlements.AsNoTracking().SingleAsync(item => item.id == SettlementId);
    }

    private const string TermsSnapshot = """
        {"settlementLeg":"projectUnit","chainType":"Simulated","isBuy":true,"projectReference":"project-krg",
         "projectAssetId":"asset-krg","reservePartition":"sponsor","platformAmountBaseUnits":"5000",
         "projectUnitAmountBaseUnits":"1234","purpose":"sponsorship",
         "releaseNotBefore":"2026-11-25T10:15:30.1234567+00:00",
         "declaredRate":{"projectTokenConfigId":"config-krg","ardaPerWholeProjectUnit":"4.0518638573743922",
           "usdMajorUnitsPerWholeProjectUnit":"0.0405","projectUnitDecimals":2,"source":"tenant-declared",
           "declaredAt":"2026-10-25T08:00:00.9876543+00:00","version":"3"}}
        """;

    private static string NodeFailure(string code)
        => $$$"""{"isError":true,"message":"node refusal","result":null,"code":"{{{code}}}"}""";

    private static string AcceptedReceipt(Guid operationId)
        => $$$"""
           {"isError":false,"message":"Exchange completed.","result":{"receiptReference":"rcpt-krg",
            "operationId":"{{{operationId:D}}}","state":"Confirmed","isTerminal":true,"requiresReconciliation":false,
            "replayed":false,"amountSpent":"5000","amountReceived":"1234"}}
           """;

    /// <summary>The node's HTTP edge: one scripted answer per route, every request recorded.</summary>
    private sealed class FakeNode : HttpMessageHandler
    {
        private (HttpStatusCode Status, string Body) _exchange = (HttpStatusCode.ServiceUnavailable, string.Empty);
        private (HttpStatusCode Status, string Body) _receipt = (HttpStatusCode.ServiceUnavailable, string.Empty);

        public List<RecordedRequest> Requests { get; } = new();

        public IEnumerable<RecordedRequest> Exchanges => Requests.Where(request => request.Path == ExchangePath);

        public void OnExchange(HttpStatusCode status, string body) => _exchange = (status, body);

        public void OnReceipt(HttpStatusCode status, string body) => _receipt = (status, body);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(ct);
            var key = request.Headers.TryGetValues("Idempotency-Key", out var values) ? values.Single() : null;
            Requests.Add(new RecordedRequest(path, key, body));

            var (status, responseBody) = path.StartsWith("/api/exchange/receipt/", StringComparison.Ordinal)
                ? _receipt
                : _exchange;
            path.Should().BeOneOf(ExchangePath, ReceiptPath);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed record RecordedRequest(string Path, string? IdempotencyKey, string Body);

    private sealed class RecordingAlerts : IOperatorAlertService
    {
        public List<EconomicOperatorAlert> Raised { get; } = new();

        public Task RaiseAsync(EconomicOperatorAlert alert, CancellationToken ct = default)
        {
            Raised.Add(alert);
            return Task.CompletedTask;
        }
    }
}

/// <summary>The rule and the composition root, which need no database and so stay out of the Database category.</summary>
public sealed class KeyRotationGuardWiringTests
{
    private const string OldKey = ValueKeyFixture.ValueApiKey;

    [Fact]
    public void TheRule_EvaluatesEveryOutboxStampTogether_InAnyOrder()
    {
        var running = AzoaValueKeyFingerprint.Of(OldKey);
        ValueKeyRule.Evaluate(running, new string?[] { running, "bbbbbbbbbbbb" }, running).Should().Be(ValueKeyVerdict.Mismatch);
        ValueKeyRule.Evaluate(running, new string?[] { "bbbbbbbbbbbb", running }, running).Should().Be(ValueKeyVerdict.Mismatch);
        ValueKeyRule.Evaluate(running, new string?[] { running, running }, running).Should().Be(ValueKeyVerdict.Matches);
    }

    [Theory]
    [InlineData(null, null, "aaaaaaaaaaaa", ValueKeyVerdict.Unproven)]
    [InlineData("aaaaaaaaaaaa", null, "aaaaaaaaaaaa", ValueKeyVerdict.Matches)]
    [InlineData("aaaaaaaaaaaa", "aaaaaaaaaaaa", "aaaaaaaaaaaa", ValueKeyVerdict.Matches)]
    [InlineData("aaaaaaaaaaaa", "bbbbbbbbbbbb", "aaaaaaaaaaaa", ValueKeyVerdict.Mismatch)]
    [InlineData("bbbbbbbbbbbb", null, "aaaaaaaaaaaa", ValueKeyVerdict.Mismatch)]
    [InlineData(null, "bbbbbbbbbbbb", "aaaaaaaaaaaa", ValueKeyVerdict.Mismatch)]
    [InlineData("aaaaaaaaaaaa", null, "", ValueKeyVerdict.Mismatch)]
    public void TheRule_ComparesEveryStampOnTheRowWithTheRunningKey(
        string? settlementStamp, string? outboxStamp, string running, ValueKeyVerdict expected)
        => ValueKeyRule.Evaluate(settlementStamp, outboxStamp, running).Should().Be(expected);

    [Fact]
    public void TheRealContainerResolvesTheGuardTheStoreAndTheRunningKeysFingerprint()
    {
        var configuration = new ConfigurationManager
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=ardanova_di_test;Username=postgres;Password=not-used",
            ["Azoa:ValueApiKey"] = OldKey,
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication();
        services.AddInfrastructure(configuration);
        services.SuppressManyServiceProvidersCreatedWarning();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<ISettlementValueKeyGuard>().Should().BeOfType<SettlementValueKeyGuard>();
        scope.ServiceProvider.GetRequiredService<IEconomicOutboxLeaseStore>().Should().BeOfType<EconomicOutboxLeaseStore>();
        provider.GetRequiredService<IAzoaValueKeyIdentity>().Fingerprint.Should().Be(AzoaValueKeyFingerprint.Of(OldKey));
    }
}
