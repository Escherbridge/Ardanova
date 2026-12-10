namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.NameTranslation;
using System.Text.Json.Nodes;
using UnitOfWorkOverContext = ArdaNova.Infrastructure.UnitOfWork.UnitOfWork;

/// <summary>
/// The money-records migration applied the way deploys apply it (every Prisma migration.sql in order,
/// one transaction each), then EF writing and reading the new tables through the real repositories.
/// Unlike the EnsureCreated flows, the schema here is Prisma's, so a column-name or type mismatch
/// between the EF model and the migration fails these tests.
/// </summary>
[Trait("Category", "Database")]
public sealed class MoneyRecordsMigrationFlowTests : IAsyncLifetime
{
    private const string MoneyRecordsMigration = "20261201000000_production_readiness_money_records";
    private const string UserId = "money-user";

    private string? _connectionString;
    private NpgsqlDataSource? _dataSource;
    private DbContextOptions<ArdaNovaDbContext>? _options;

    public async Task InitializeAsync()
    {
        _connectionString = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_money_" + Guid.NewGuid().ToString("N")[..12],
        }.ConnectionString;
        await using var admin = new NpgsqlConnection(PostgresTestServer.ConnectionString!);
        await admin.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{new NpgsqlConnectionStringBuilder(_connectionString).Database}\"", admin);
        await create.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
        if (_connectionString is null)
            return;
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(PostgresTestServer.ConnectionString!);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand(
            $"DROP DATABASE IF EXISTS \"{new NpgsqlConnectionStringBuilder(_connectionString).Database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    [PostgresFact]
    public async Task FullHistoryOnAnEmptyDatabase_EfRoundTripsACashOutIntentAndADisclosureAcknowledgement()
    {
        await ApplyMigrationsAsync(MigrationDirectories());
        await SqlAsync($"INSERT INTO \"User\"(id, email, \"updatedAt\") VALUES ('{UserId}', 'money@example.test', now())");
        BuildEf();
        var at = new DateTime(2026, 12, 1, 9, 30, 15, 123, DateTimeKind.Utc);

        await using (var context = NewContext())
        {
            var versions = new Repository<DisclosureVersion>(context);
            var acknowledgements = new Repository<DisclosureAcknowledgement>(context);
            var cashOuts = new Repository<CashOutIntent>(context);
            await versions.AddAsync(new DisclosureVersion
            {
                id = "dv-1", scope = "sponsorship", version = "funding-disclosure-v2",
                textHash = new string('a', 64), body = "Disclosure text.", publishedAt = at, createdAt = at,
            });
            await acknowledgements.AddAsync(new DisclosureAcknowledgement
            {
                id = "ack-1", userId = UserId, disclosureVersionId = "dv-1", contextKey = "funding:key-1", acceptedAt = at,
            });
            await cashOuts.AddAsync(new CashOutIntent
            {
                id = "co-1", userId = UserId, avatarId = "4b3e1f0a-8c2d-4e6f-9a1b-2c3d4e5f6a7b", requestKey = "withdraw-1",
                amountMinorUnits = 9_007_199_254_740_993, currencyCode = "USD", createdAt = at, updatedAt = at,
            });
            await new UnitOfWorkOverContext(context).SaveChangesAsync();
        }

        // Adopt the node's id, as the cash-out writer will after the withdraw call answers.
        await using (var context = NewContext())
        {
            var cashOuts = new Repository<CashOutIntent>(context);
            var record = await cashOuts.FindOneAsync(r => r.userId == UserId && r.requestKey == "withdraw-1");
            record!.state = CashOutIntentState.SUBMITTED;
            record.nodeIntentId = "node-cashout-1";
            record.lastCheckedAt = at.AddMinutes(1);
            await new UnitOfWorkOverContext(context).SaveChangesAsync();
        }

        await using (var context = NewContext())
        {
            var record = await new Repository<CashOutIntent>(context).GetByIdAsync("co-1");
            record!.state.Should().Be(CashOutIntentState.SUBMITTED);
            record.nodeIntentId.Should().Be("node-cashout-1");
            record.amountMinorUnits.Should().Be(9_007_199_254_740_993, "a bigint past 2^53 survives the round trip");
            record.createdAt.Should().Be(at);
            record.createdAt.Kind.Should().Be(DateTimeKind.Utc);
            record.lastCheckedAt.Should().Be(at.AddMinutes(1));

            var acknowledgement = await new Repository<DisclosureAcknowledgement>(context)
                .FindOneAsync(a => a.userId == UserId && a.DisclosureVersion!.scope == "sponsorship");
            acknowledgement!.contextKey.Should().Be("funding:key-1");
            acknowledgement.acceptedAt.Should().Be(at);
        }

        // The database, not the writer, refuses a second row under the same identity.
        (await UniqueViolationAsync(new CashOutIntent
        {
            id = "co-2", userId = UserId, avatarId = "a", requestKey = "withdraw-1",
            amountMinorUnits = 1, currencyCode = "USD", createdAt = at, updatedAt = at,
        })).Should().Be("CashOutIntent_userId_requestKey_key");
        (await UniqueViolationAsync(new DisclosureAcknowledgement
        {
            id = "ack-2", userId = UserId, disclosureVersionId = "dv-1", contextKey = "funding:key-1", acceptedAt = at,
        })).Should().Be("DisclosureAcknowledgement_userId_disclosureVersionId_contex_key");
    }

    [PostgresFact]
    public async Task FullHistoryOnAnEmptyDatabase_HoldIntentsAndReversalsAreKeyedOnce()
    {
        await ApplyMigrationsAsync(MigrationDirectories());
        await SqlAsync($"INSERT INTO \"User\"(id, email, \"updatedAt\") VALUES ('{UserId}', 'money@example.test', now())");
        BuildEf();
        var at = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        await using (var context = NewContext())
        {
            await new Repository<HoldOpenIntent>(context).AddAsync(new HoldOpenIntent
            {
                id = "hold-intent-1", holdChain = "algorand", holdId = "hold-1", purpose = "escrow",
                assetId = "123", amountBaseUnits = "1000000", createdAt = at, updatedAt = at,
            });
            await new Repository<PayoutRequest>(context).AddAsync(NewPayout("payout-1", "receipt-1", at));
            await new UnitOfWorkOverContext(context).SaveChangesAsync();
        }

        await using (var context = NewContext())
        {
            var hold = await new Repository<HoldOpenIntent>(context).GetByIdAsync("hold-intent-1");
            hold!.state.Should().Be(HoldOpenIntentState.PENDING);
            var payout = await new Repository<PayoutRequest>(context).GetByIdAsync("payout-1");
            payout!.status.Should().Be(PayoutStatus.REVERSED);
            payout.reversalShortfallMinorUnits.Should().Be(250);
            payout.reversedAt.Should().Be(at);
        }

        (await UniqueViolationAsync(new HoldOpenIntent
        {
            id = "hold-intent-2", holdChain = "algorand", holdId = "hold-1", purpose = "escrow",
            assetId = "123", amountBaseUnits = "1", createdAt = at, updatedAt = at,
        })).Should().Be("HoldOpenIntent_holdId_key");
        (await UniqueViolationAsync(NewPayout("payout-2", "receipt-1", at)))
            .Should().Be("PayoutRequest_reversalReceiptReference_key");
    }

    [PostgresFact]
    public async Task FullHistoryOnAnEmptyDatabase_MandatesHandoffsAndCashOutReversalsAreKeyedOnce()
    {
        await ApplyMigrationsAsync(MigrationDirectories());
        await SqlAsync($"INSERT INTO \"User\"(id, email, \"updatedAt\") VALUES ('{UserId}', 'money@example.test', now())");
        BuildEf();
        var at = new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);

        await using (var context = NewContext())
        {
            await new Repository<ReleaseMandateAttempt>(context).AddAsync(NewMandate("mandate-1", "window-1", "mandate-key-1", "release-receipt-1", at));
            await new Repository<AccountHandoffAttempt>(context).AddAsync(NewHandoff("handoff-1", "request-1", at));
            await new Repository<ReleaseMandateAcknowledgement>(context).AddAsync(NewAcknowledgement("ack-m1", "mandate-node-1", at));
            await new Repository<CashOutIntent>(context).AddAsync(NewCashOut("co-r1", "withdraw-r1", "cashout-receipt-1", at));
            await new UnitOfWorkOverContext(context).SaveChangesAsync();
        }

        await using (var context = NewContext())
        {
            var mandate = await new Repository<ReleaseMandateAttempt>(context).GetByIdAsync("mandate-1");
            mandate!.state.Should().Be(ReleaseMandateAttemptState.UNKNOWN);
            mandate.leaseUntil.Should().Be(at.AddMinutes(5));
            mandate.expiresAt.Should().Be(at.AddHours(1), "fixed at the first attempt");
            mandate.requestPayloadHash.Should().Be("hash-mandate-1");
            var acknowledgement = await new Repository<ReleaseMandateAcknowledgement>(context).GetByIdAsync("ack-m1");
            acknowledgement!.acknowledgedAt.Should().Be(at);
            acknowledgement.acknowledgedByUserId.Should().Be(UserId);
            var handoff = await new Repository<AccountHandoffAttempt>(context)
                .FindOneAsync(h => h.userId == UserId && h.requestId == "request-1");
            handoff!.state.Should().Be(AccountHandoffAttemptState.REQUESTED);
            handoff.expiresAt.Should().Be(at.AddDays(1));
        }

        (await UniqueViolationAsync(NewMandate("mandate-2", "window-1", "mandate-key-2", null, at)))
            .Should().Be("ReleaseMandateAttempt_windowKey_key");
        (await UniqueViolationAsync(NewMandate("mandate-3", "window-3", "mandate-key-1", null, at)))
            .Should().Be("ReleaseMandateAttempt_requestKey_key");
        (await UniqueViolationAsync(NewMandate("mandate-4", "window-4", "mandate-key-4", "release-receipt-1", at)))
            .Should().Be("ReleaseMandateAttempt_nodeReceiptReference_key");
        (await UniqueViolationAsync(NewMandate("mandate-5", "window-5", "mandate-key-5", null, at, mandateId: "mandate-node-mandate-1")))
            .Should().Be("ReleaseMandateAttempt_mandateId_key");
        (await UniqueViolationAsync(NewAcknowledgement("ack-m2", "mandate-node-1", at)))
            .Should().Be("ReleaseMandateAcknowledgement_mandateId_key");
        (await UniqueViolationAsync(NewHandoff("handoff-2", "request-1", at)))
            .Should().Be("AccountHandoffAttempt_requestId_key");
        (await UniqueViolationAsync(NewCashOut("co-r2", "withdraw-r2", "cashout-receipt-1", at)))
            .Should().Be("CashOutIntent_reversalReceiptReference_key");
    }

    [PostgresFact]
    public async Task RoundTwo_RearmEventsRepeatTermsAcknowledgementIsKeyedOnceAndNewColumnsRoundTrip()
    {
        await ApplyMigrationsAsync(MigrationDirectories());
        await SqlAsync($"INSERT INTO \"User\"(id, email, \"updatedAt\") VALUES ('{UserId}', 'money@example.test', now())");
        BuildEf();
        var at = new DateTime(2026, 12, 3, 7, 45, 30, 456, DateTimeKind.Utc);

        await using (var context = NewContext())
        {
            await new Repository<DisclosureVersion>(context).AddAsync(new DisclosureVersion
            {
                id = "dv-terms", scope = "release-terms", version = "release-terms-v1",
                textHash = new string('b', 64), body = "Release terms.", publishedAt = at, createdAt = at,
            });
            await new Repository<ReleaseMandateRearmEvent>(context).AddAsync(NewRearm("rearm-1", "REFUSED", "TOO_SOON", at));
            await new Repository<ReleaseMandateRearmEvent>(context).AddAsync(NewRearm("rearm-2", "REARMED", null, at.AddMinutes(1)));
            await new Repository<ReleaseTermsAcknowledgement>(context).AddAsync(NewTermsAcknowledgement("terms-1", "hash-1", at));
            await new Repository<CashOutIntent>(context).AddAsync(NewCashOut("co-n1", "withdraw-n1", "cashout-receipt-n1", at));
            await new Repository<CashOutIntent>(context).AddAsync(new CashOutIntent
            {
                id = "co-n2", userId = UserId, avatarId = "a", requestKey = "withdraw-n2", amountMinorUnits = 5, currencyCode = "USD",
                attemptCount = 3, createdAt = at, updatedAt = at,
            });
            var payout = NewPayout("payout-n1", "receipt-n1", at);
            payout.valueKeyFingerprint = "abcdef012345";
            payout.sendStartedAt = at.AddSeconds(5);
            await new Repository<PayoutRequest>(context).AddAsync(payout);
            await new UnitOfWorkOverContext(context).SaveChangesAsync();
        }

        await using (var context = NewContext())
        {
            var events = await context.ReleaseMandateRearmEvents.Where(e => e.tokenAllocationId == "allocation-1" && e.holdId == "window-1")
                .OrderBy(e => e.createdAt).ToListAsync();
            events.Select(e => (e.id, e.outcome, e.refusalCode)).Should().Equal(("rearm-1", "REFUSED", "TOO_SOON"), ("rearm-2", "REARMED", null));
            events[0].actorUserId.Should().Be(UserId);
            events[0].mandateIdsJson.Should().Be("[\"m-1\"]");
            events[0].createdAt.Should().Be(at);
            events[0].createdAt.Kind.Should().Be(DateTimeKind.Utc);

            var terms = await context.ReleaseTermsAcknowledgements.SingleAsync(t => t.userId == UserId && t.holdId == "hold-1");
            terms.holdVersion.Should().Be(9_007_199_254_740_993);
            terms.definitionHash.Should().Be("hash-1");
            terms.disclosureVersionId.Should().Be("dv-terms");
            terms.acknowledgedAt.Should().Be(at);

            (await context.CashOutIntents.SingleAsync(c => c.id == "co-n1")).attemptCount.Should().Be(0, "a writer that never sets it stores 0");
            (await context.CashOutIntents.SingleAsync(c => c.id == "co-n2")).attemptCount.Should().Be(3);
            var stamped = await context.PayoutRequests.SingleAsync(p => p.id == "payout-n1");
            stamped.valueKeyFingerprint.Should().Be("abcdef012345");
            stamped.sendStartedAt.Should().Be(at.AddSeconds(5));
            stamped.sendStartedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
        }

        // A repeat re-arm for the same allocation and window is accepted: the table has no unique key.
        (await UniqueViolationAsync(NewRearm("rearm-3", "REFUSED", "TOO_SOON", at.AddMinutes(2)))).Should().BeNull();
        (await ScalarAsync("""SELECT count(*) FROM "ReleaseMandateRearmEvent" WHERE "tokenAllocationId" = 'allocation-1' AND "holdId" = 'window-1'""")).Should().Be("3");

        (await UniqueViolationAsync(NewTermsAcknowledgement("terms-2", "hash-1", at)))
            .Should().Be("ReleaseTermsAcknowledgement_userId_holdId_definitionHash_key");
        (await UniqueViolationAsync(NewTermsAcknowledgement("terms-3", "hash-2", at))).Should().BeNull("a changed definition hash is a new row");
    }

    private static ReleaseMandateRearmEvent NewRearm(string id, string outcome, string? refusalCode, DateTime at) => new()
    {
        id = id, tokenAllocationId = "allocation-1", holdId = "window-1", actorUserId = UserId, reason = "operator re-arm",
        mandateIdsJson = "[\"m-1\"]", outcome = outcome, refusalCode = refusalCode, createdAt = at,
    };

    private static ReleaseTermsAcknowledgement NewTermsAcknowledgement(string id, string definitionHash, DateTime at) => new()
    {
        id = id, userId = UserId, tokenAllocationId = "allocation-1", holdId = "hold-1", holdVersion = 9_007_199_254_740_993,
        definitionHash = definitionHash, disclosureVersionId = "dv-terms", acknowledgedAt = at,
    };

    [PostgresFact]
    public async Task FeedSubjectsExpand_LegacyPostReadsZeroNewColumnsRoundTripAndActivityIsKeyedAndCascades()
    {
        await ApplyMigrationsAsync(MigrationDirectories());
        await SqlAsync($"INSERT INTO \"User\"(id, email, \"updatedAt\") VALUES ('{UserId}', 'money@example.test', now())");
        BuildEf();
        var at = new DateTime(2026, 12, 4, 10, 0, 0, 250, DateTimeKind.Utc);
        var subject = NewPost("post-subject", at);
        subject.subjectKind = FeedSubjectKind.TASK;
        subject.subjectId = "task-1";
        subject.lastActivityAt = at.AddMinutes(5);
        subject.activityState = "CLAIMED";
        subject.activityCount = 2;
        subject.snapshot = """{"title": "Ship the feed", "tags": ["feed"]}""";

        await using (var context = NewContext())
        {
            await new Repository<Post>(context).AddAsync(NewPost("post-legacy", at));
            await new Repository<Post>(context).AddAsync(subject);
            await new Repository<FeedActivity>(context).AddAsync(NewActivity("activity-1", "post-subject", "TASK:task-1:CLAIMED", at.AddMinutes(5)));
            await new UnitOfWorkOverContext(context).SaveChangesAsync();
        }

        await using (var context = NewContext())
        {
            var legacy = await context.Posts.SingleAsync(p => p.id == "post-legacy");
            legacy.activityCount.Should().Be(0, "a Post that never sets activityCount is written as 0");
            legacy.subjectKind.Should().BeNull();
            legacy.subjectId.Should().BeNull();
            legacy.lastActivityAt.Should().BeNull();

            var row = await context.Posts.SingleAsync(p => p.id == "post-subject");
            row.subjectKind.Should().Be(FeedSubjectKind.TASK);
            row.subjectId.Should().Be("task-1");
            row.activityState.Should().Be("CLAIMED");
            row.activityCount.Should().Be(2);
            row.lastActivityAt.Should().Be(at.AddMinutes(5));
            row.lastActivityAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
            row.snapshot.Should().NotBeNull();
            subject.snapshot.Should().NotBeNull();
            JsonNode.DeepEquals(JsonNode.Parse(row.snapshot!), JsonNode.Parse(subject.snapshot!)).Should().BeTrue("jsonb keeps the document, whitespace aside");

            var activity = await context.FeedActivities.SingleAsync(a => a.postId == "post-subject");
            activity.sourceKey.Should().Be("TASK:task-1:CLAIMED");
            activity.actorId.Should().Be(UserId);
            activity.occurredAt.Should().Be(at.AddMinutes(5));
            activity.occurredAt.Kind.Should().Be(DateTimeKind.Utc);
            activity.createdAt.Kind.Should().Be(DateTimeKind.Utc);
        }

        (await UniqueViolationAsync(NewActivity("activity-2", "post-subject", "TASK:task-1:CLAIMED", at.AddMinutes(6))))
            .Should().Be("FeedActivity_sourceKey_key", "projector writes are idempotent per sourceKey");

        await using (var context = NewContext())
        {
            context.Posts.Remove(await context.Posts.SingleAsync(p => p.id == "post-subject"));
            await new UnitOfWorkOverContext(context).SaveChangesAsync();
        }
        (await ScalarAsync("""SELECT count(*) FROM "FeedActivity" WHERE "postId" = 'post-subject'"""))
            .Should().Be("0", "deleting a card removes its activity");
    }

    private static Post NewPost(string id, DateTime at) => new()
    {
        id = id, authorId = UserId, type = PostType.POST, visibility = PostVisibility.PUBLIC, content = $"Card {id}.",
        createdAt = at, updatedAt = at,
    };

    private static FeedActivity NewActivity(string id, string postId, string sourceKey, DateTime at) => new()
    {
        id = id, postId = postId, kind = "TASK", state = "CLAIMED", actorId = UserId, occurredAt = at, sourceKey = sourceKey, createdAt = at,
    };

    private static ReleaseMandateAttempt NewMandate(string id, string window, string key, string? receipt, DateTime at, string? mandateId = null) => new()
    {
        id = id, tokenAllocationId = "allocation-1", holdId = "worker-hold-1", windowKey = window, requestKey = key,
        state = ReleaseMandateAttemptState.UNKNOWN, attemptCount = 1, leaseUntil = at.AddMinutes(5),
        nodeReceiptReference = receipt, mandateId = mandateId ?? "mandate-node-" + id, expiresAt = at.AddHours(1),
        requestPayloadHash = "hash-" + id, createdAt = at, updatedAt = at,
    };

    private static ReleaseMandateAcknowledgement NewAcknowledgement(string id, string mandateId, DateTime at) => new()
    {
        id = id, tokenAllocationId = "allocation-1", mandateId = mandateId, acknowledgedByUserId = UserId, acknowledgedAt = at,
    };

    private static AccountHandoffAttempt NewHandoff(string id, string requestId, DateTime at) => new()
    {
        id = id, userId = UserId, requestId = requestId, expiresAt = at.AddDays(1), createdAt = at, updatedAt = at,
    };

    private static CashOutIntent NewCashOut(string id, string key, string receipt, DateTime at) => new()
    {
        id = id, userId = UserId, avatarId = "a", requestKey = key, amountMinorUnits = 100, currencyCode = "USD",
        state = CashOutIntentState.REVERSED, reversedAt = at, reversalReceiptReference = receipt, createdAt = at, updatedAt = at,
    };

    [PostgresFact]
    public async Task OverAPopulatedPreviousSchema_ExistingRowsAreUntouchedAndNewColumnsAreNull()
    {
        var directories = MigrationDirectories();
        var underTest = directories.FindIndex(d => d.Name == MoneyRecordsMigration);
        underTest.Should().BeGreaterThanOrEqualTo(0, "the migration under test must exist");
        await ApplyMigrationsAsync(directories.Take(underTest));
        await SqlAsync($$"""
            INSERT INTO "User"(id, email, "updatedAt") VALUES ('{{UserId}}', 'money@example.test', now());
            INSERT INTO "PayoutRequest"(id, "userId", "sourceTokenAmount", "holderClass", "gateStatusAtRequest", status)
              VALUES ('legacy-1', '{{UserId}}', 0, 'INVESTOR', 'FAILED', 'PENDING'),
                     ('legacy-2', '{{UserId}}', 0, 'INVESTOR', 'FAILED', 'COMPLETED');
            INSERT INTO "PlatformTreasury"(id, "ardaTotalSupply", "updatedAt") VALUES ('treasury', 1000000, now());
            INSERT INTO "PlatformTreasuryTransaction"(id, type, amount, "balanceAfter", "amountMinorUnits", "azoaIdempotencyKey")
              VALUES ('receipt-1', 'FUNDING_INFLOW', 9, 9, 900, 'exchange:one'),
                     ('receipt-2', 'FUNDING_INFLOW', 1, 10, 100, NULL);
            INSERT INTO "EconomicSettlement"(id, kind, "idempotencyKey", "beneficiaryUserId", "assetCode", amount, "updatedAt")
              VALUES ('settlement-1', 'EXCHANGE', 'exchange:one', '{{UserId}}', 'ARDA', 9, now());
            INSERT INTO "EconomicOutbox"(id, "settlementId", status, "updatedAt") VALUES ('outbox-1', 'settlement-1', 'COMPLETED', now());
            """);
        var before = await ScalarAsync("""
            SELECT string_agg(id || ':' || status || ':' || coalesce("requestKey", '-'), ',' ORDER BY id) FROM "PayoutRequest"
            """);

        await ApplyMigrationsAsync(directories.Skip(underTest).Take(1));

        (await ScalarAsync("""
            SELECT string_agg(id || ':' || status || ':' || coalesce("requestKey", '-'), ',' ORDER BY id) FROM "PayoutRequest"
            """)).Should().Be(before);
        (await ScalarAsync("""
            SELECT (SELECT count(*) FROM "PayoutRequest" WHERE "reversedAt" IS NOT NULL OR "reversalReceiptReference" IS NOT NULL)
                 + (SELECT count(*) FROM "PlatformTreasuryTransaction" WHERE "requestKey" IS NOT NULL OR "platformAmountBaseUnits" IS NOT NULL)
                 + (SELECT count(*) FROM "PlatformTreasury" WHERE "lastReconcileAttemptAt" IS NOT NULL OR "lastReconcileOutcome" IS NOT NULL)
                 + (SELECT count(*) FROM "EconomicOutbox" WHERE "valueKeyFingerprint" IS NOT NULL OR status <> 'COMPLETED')
                 + (SELECT count(*) FROM "EconomicSettlement" WHERE "valueKeyFingerprint" IS NOT NULL OR "sendStartedAt" IS NOT NULL)
            """)).Should().Be("0", "existing rows get NULL, never a backfilled value");
        (await ScalarAsync("""SELECT count(*) FROM "PlatformTreasuryTransaction" WHERE "amountMinorUnits" IN (900, 100)"""))
            .Should().Be("2");
    }

    private static PayoutRequest NewPayout(string id, string receipt, DateTime at) => new()
    {
        id = id, userId = UserId, sourceTokenAmount = 0, holderClass = TokenHolderClass.INVESTOR,
        gateStatusAtRequest = ProjectGateStatus.FAILED, status = PayoutStatus.REVERSED, requestedAt = at,
        reversedAt = at, reversalReasonCode = "chargeback", reversalReceiptReference = receipt, reversalShortfallMinorUnits = 250,
    };

    /// <summary>Adds the entity in a fresh context and returns the unique constraint PostgreSQL refused it on.</summary>
    private async Task<string?> UniqueViolationAsync(object entity)
    {
        await using var context = NewContext();
        context.Add(entity);
        try
        {
            await new UnitOfWorkOverContext(context).SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique)
        {
            return unique.ConstraintName;
        }
    }

    private static List<DirectoryInfo> MigrationDirectories()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var migrations = new DirectoryInfo(Path.Combine(directory.FullName, "ardanova-client", "prisma", "migrations"));
            if (migrations.Exists)
                return migrations.GetDirectories().Where(d => File.Exists(Path.Combine(d.FullName, "migration.sql")))
                    .OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
        }
        throw new InvalidOperationException("ardanova-client/prisma/migrations was not found above " + AppContext.BaseDirectory);
    }

    /// <summary>
    /// Applies each migration.sql as `prisma migrate deploy` does: a multi-statement file runs as one
    /// transaction; the single-statement CREATE INDEX CONCURRENTLY file cannot, and Prisma runs it bare.
    /// </summary>
    private async Task ApplyMigrationsAsync(IEnumerable<DirectoryInfo> directories)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        foreach (var directory in directories)
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "migration.sql"));
            var concurrently = sql.Split('\n').Any(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)
                && line.Contains("CONCURRENTLY", StringComparison.OrdinalIgnoreCase));
            await using var transaction = concurrently ? null : await connection.BeginTransactionAsync();
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync();
            if (transaction is not null)
                await transaction.CommitAsync();
        }
    }

    private async Task SqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string?> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    /// <summary>EF over the migrated database with the enum mapping DependencyInjection uses (built after the enums exist).</summary>
    private void BuildEf()
    {
        var translator = new NpgsqlNullNameTranslator();
        var enumTypes = typeof(CashOutIntentState).Assembly.GetTypes()
            .Where(type => type.IsEnum && type.Namespace == "ArdaNova.Domain.Models.Enums")
            .ToList();
        var builder = new NpgsqlDataSourceBuilder(_connectionString);
        foreach (var enumType in enumTypes)
            builder.MapEnum(enumType, enumType.Name, translator);
        _dataSource = builder.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>()
            .UseNpgsql(_dataSource, npgsql =>
            {
                foreach (var enumType in enumTypes)
                    npgsql.MapEnum(enumType, enumType.Name, "public", translator);
            })
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options;
    }

    private ArdaNovaDbContext NewContext() => new(_options!);
}
