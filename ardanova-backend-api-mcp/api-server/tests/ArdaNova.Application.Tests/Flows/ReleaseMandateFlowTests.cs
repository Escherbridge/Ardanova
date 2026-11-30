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

/// <summary>
/// Matured worker windows released through AZOA's mandate door: real Postgres, AZOA faked at HTTP.
/// There is no controller in this slice (the sweep is the only entry), so the service is the highest public seam.
/// The fake follows AZOA main a4c25b4e; each behaviour it models cites the node file and line it copies.
/// </summary>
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
        db.Users.Add(new User { id = "operator", email = "operator@example.test", createdAt = now, updatedAt = now });
        db.Users.Add(new User { id = "worker", email = "worker@example.test", createdAt = now, updatedAt = now,
            azoaAvatarId = WorkerAvatar.ToString(), azoaWalletId = WorkerWallet.ToString(), azoaWalletAddress = FakeAzoa.WorkerAddress });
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
    public async Task SwitchOffRefusesEveryEntryAndMakesNoCall()
    {
        var service = Service(ReleaseMandateSwitch.Off);

        (await SweepAsync(Window.AddDays(1), service)).Should().Be(ReleaseMandateSweep.Nothing);
        (await service.RearmAsync("alloc-1", ["m-1"], "operator")).Should().Be(new ReleaseMandateRearm(false, ReleaseMandateRearm.SwitchedOff));

        service.Capability.Available.Should().BeFalse();
        _azoa.Calls.Should().BeEmpty();
        (await StateAsync()).Should().Be(AzoaHoldStates.Held);
        (await AttemptsAsync()).Should().BeEmpty("a switched-off sweep does not even write intent");
    }

    [PostgresFact]
    public async Task WindowNotYetMaturedSendsNothingAndWritesNoIntent()
    {
        await SweepAsync(Window.AddMinutes(-1));

        _azoa.Calls.Should().BeEmpty();
        (await AttemptsAsync()).Should().BeEmpty();
        (await StateAsync()).Should().Be(AzoaHoldStates.Held);
    }

    [PostgresFact]
    public async Task OfferThenAcceptIsNotARelease_ReleasedOnlyWhenTheMandateReadsCompleted()
    {
        var at = Window.AddMinutes(1);
        await SweepAsync(at);

        var offer = JsonDocument.Parse(_azoa.Offers.Single()).RootElement;
        offer.GetProperty("holdVersion").GetInt64().Should().Be(FakeAzoa.InitialVersion, "the offer is built from the liability read");
        offer.GetProperty("terms").GetProperty("definitionHash").GetString().Should().Be(FakeAzoa.DefinitionHash);
        offer.GetProperty("terms").GetProperty("notBefore").GetDateTimeOffset().Should().Be(Window);
        offer.GetProperty("terms").GetProperty("recipient").GetProperty("id").GetGuid().Should().Be(WorkerWallet);
        var attempt = (await AttemptsAsync()).Single();
        attempt.state.Should().Be(ReleaseMandateAttemptState.PENDING, "accepted but not yet released");
        attempt.mandateId.Should().StartWith("node-mandate-", "the id is AZOA's answer, not a local prediction");
        attempt.requestKey.Should().Be(offer.GetProperty("requestId").GetGuid().ToString("N"));
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);

        await SweepAsync(at + AfterLease);
        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.PENDING, "AZOA's worker has not released yet");

        _azoa.Complete("operation-1");
        await SweepAsync(at + AfterLease + AfterLease);

        var released = (await AttemptsAsync()).Single();
        released.state.Should().Be(ReleaseMandateAttemptState.RELEASED);
        released.nodeReceiptReference.Should().Be("operation-1");
        (await StateAsync()).Should().Be(ReleaseMandateStates.Released);
        _azoa.Offers.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task CrashBetweenIntentAndCallResumesWithTheSameRequestIdAndEndsWithOneMandate()
    {
        var at = Window.AddMinutes(1);
        _azoa.CrashOnNextOffer = true;
        await FluentActions.Awaiting(() => SweepAsync(at)).Should().ThrowAsync<ProcessCrash>();
        await Task.Delay(1500);

        var crashed = (await AttemptsAsync()).Single();
        crashed.state.Should().Be(ReleaseMandateAttemptState.PENDING);
        crashed.requestPayloadHash.Should().NotBeNullOrEmpty("the intent is committed before the call");
        crashed.expiresAt.Should().NotBeNull();
        _azoa.Offers.Should().BeEmpty("the process died before the request left");

        await SweepAsync(at + AfterLease);

        var resumed = (await AttemptsAsync()).Single();
        resumed.requestKey.Should().Be(crashed.requestKey, "a retry after a crash replays the stored request id");
        JsonDocument.Parse(_azoa.Offers.Single()).RootElement.GetProperty("requestId").GetGuid().ToString("N").Should().Be(crashed.requestKey);
        _azoa.Mandates.Should().ContainSingle();
        resumed.attemptCount.Should().Be(2);
    }

    [PostgresFact]
    public async Task LostOfferResponseIsUnknownThenReplaysTheSameRequestToOneMandate()
    {
        var at = Window.AddMinutes(1);
        _azoa.TimeOutNextOffer = true;
        (await SweepAsync(at)).Ambiguous.Should().Be(1);

        var unknown = (await AttemptsAsync()).Single();
        unknown.state.Should().Be(ReleaseMandateAttemptState.UNKNOWN, "a timeout is never recorded as a definite answer");
        (await StateAsync()).Should().Be(ReleaseMandateStates.Pending);

        await SweepAsync(at.AddMinutes(1));
        _azoa.Offers.Should().ContainSingle("backoff holds the row for one lease");

        await SweepAsync(at + AfterLease);
        _azoa.Offers.Should().HaveCount(2);
        _azoa.Offers[1].Should().Be(_azoa.Offers[0], "the replay resends the same request id and bytes");
        _azoa.Mandates.Should().ContainSingle();
        (await AttemptsAsync()).Single().requestKey.Should().Be(unknown.requestKey);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task LostAcceptResponseIsAdoptedFromAzoasListNotOfferedAgain()
    {
        var at = Window.AddMinutes(1);
        _azoa.TimeOutNextAccept = true;
        await SweepAsync(at);
        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.UNKNOWN);

        await SweepAsync(at + AfterLease);

        _azoa.Offers.Should().ContainSingle();
        _azoa.Mandates.Should().ContainSingle();
        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.PENDING);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    // AZOA codes and statuses: HoldReleaseMandateService.cs:171-193 (HoldMandateErrorCodes.Status); guidance: Services/Hold/AGENTS.md §mandate-codes.
    [PostgresTheory]
    [InlineData(409, "HOLD_BUSY", ReleaseMandateAttemptState.REFUSED)]
    [InlineData(409, "TERMS_CHANGED", ReleaseMandateAttemptState.REFUSED)]
    [InlineData(400, "QUOTE_EXPIRED", ReleaseMandateAttemptState.REFUSED)]
    [InlineData(400, "MANDATE_EXPIRED", ReleaseMandateAttemptState.REFUSED)]
    [InlineData(400, "WINDOW_NOT_OPEN", ReleaseMandateAttemptState.REFUSED)]
    [InlineData(400, "COSTS_EXCEED_MAXIMUM", ReleaseMandateAttemptState.REFUSED)]
    [InlineData(400, "AUTHORITY_MISSING", ReleaseMandateAttemptState.REFUSED)]
    [InlineData(409, "IMMUTABLE_CONFLICT", ReleaseMandateAttemptState.REFUSED)]
    [InlineData(400, "HOLD_NOT_RELEASABLE", ReleaseMandateAttemptState.NEEDS_REVIEW)]
    [InlineData(400, "RECIPIENT_MISMATCH", ReleaseMandateAttemptState.NEEDS_REVIEW)]
    [InlineData(503, "QUOTE_UNAVAILABLE", ReleaseMandateAttemptState.UNKNOWN)]
    [InlineData(400, null, ReleaseMandateAttemptState.UNKNOWN)]
    [InlineData(400, "SOMETHING_NEW", ReleaseMandateAttemptState.UNKNOWN)]
    [InlineData(500, "TERMS_CHANGED", ReleaseMandateAttemptState.UNKNOWN)]
    public async Task EachNodeRefusalIsClassifiedByCodeAndStatusFamilyNeverByProse(int status, string? code, ReleaseMandateAttemptState expected)
    {
        _azoa.RefuseNextOffer = ((HttpStatusCode)status, code, "The original owned custody liability or beneficiary changed.");
        await SweepAsync(Window.AddMinutes(1));

        var attempt = (await AttemptsAsync()).Single();
        attempt.state.Should().Be(expected);
        _azoa.Mandates.Should().BeEmpty();
        if (expected == ReleaseMandateAttemptState.NEEDS_REVIEW)
        {
            (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
            await SweepAsync(Window.AddDays(2));
            _azoa.Offers.Should().ContainSingle("a stop code is never retried");
        }
        else
        {
            await SweepAsync(Window.AddMinutes(1) + AfterLease);
            _azoa.Offers.Should().HaveCount(2, "everything else is retried after backoff");
            (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
        }
    }

    [PostgresFact]
    public async Task StaleHoldVersionIsRefusedThenReReadAndRebuiltAsANewOffer()
    {
        var at = Window.AddMinutes(1);
        _azoa.BumpHoldVersionBeforeNextOffer = true;
        await SweepAsync(at);

        var refused = (await AttemptsAsync()).Single();
        refused.state.Should().Be(ReleaseMandateAttemptState.REFUSED);
        refused.failureCode.Should().Be("TERMS_CHANGED");
        _azoa.Mandates.Should().BeEmpty();

        await SweepAsync(at + AfterLease);

        var offers = _azoa.Offers.Select(body => JsonDocument.Parse(body).RootElement).ToList();
        offers.Select(offer => offer.GetProperty("holdVersion").GetInt64()).Should().Equal(FakeAzoa.InitialVersion, FakeAzoa.InitialVersion + 1);
        offers[1].GetProperty("requestId").GetGuid().Should().NotBe(offers[0].GetProperty("requestId").GetGuid());
        var rebuilt = (await AttemptsAsync()).Single();
        rebuilt.requestKey.Should().NotBe(refused.requestKey);
        rebuilt.state.Should().Be(ReleaseMandateAttemptState.PENDING);
        _azoa.Mandates.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task QuoteExpiredAtAcceptNeedsANewRequestIdBecauseTheSameOneReplaysTheExpiredQuote()
    {
        var at = Window.AddMinutes(1);
        _azoa.AdvanceClockAfterOffer = FakeAzoa.QuoteLife + TimeSpan.FromMinutes(1);
        await SweepAsync(at);

        var refused = (await AttemptsAsync()).Single();
        refused.state.Should().Be(ReleaseMandateAttemptState.REFUSED);
        refused.failureCode.Should().Be("QUOTE_EXPIRED");

        await SweepAsync(at + AfterLease * 3);

        _azoa.Offers.Should().HaveCount(2);
        (await AttemptsAsync()).Single().requestKey.Should().NotBe(refused.requestKey);
        _azoa.Mandates.Should().ContainSingle();
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task ImmutableConflictIsRebuiltOnceUnderANewRequestIdThenGoesToReview()
    {
        _azoa.ConflictWindows.Add(Window);
        await SweepAsync(Window.AddMinutes(1));
        var first = (await AttemptsAsync()).Single();
        first.state.Should().Be(ReleaseMandateAttemptState.REFUSED);

        await SweepAsync(Window.AddMinutes(1) + AfterLease);

        var second = (await AttemptsAsync()).Single();
        second.state.Should().Be(ReleaseMandateAttemptState.NEEDS_REVIEW);
        second.requestKey.Should().NotBe(first.requestKey);
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
        _azoa.Offers.Should().HaveCount(2);
    }

    [PostgresFact]
    public async Task RecipientWalletThatIsNotTheBeneficiarysGoesToReviewWithNoMandate()
    {
        await using (var db = NewContext())
            await db.Users.Where(user => user.id == "worker").ExecuteUpdateAsync(set => set.SetProperty(user => user.azoaWalletAddress, "SOMEONEELSESWALLET"));

        await SweepAsync(Window.AddMinutes(1));

        (await AttemptsAsync()).Single().failureCode.Should().Be("RECIPIENT_MISMATCH");
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
        _azoa.Mandates.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task RevokedMandateStopsTheWindowUntilAnOperatorAcknowledgesItByNameWithAReason()
    {
        var at = Window.AddMinutes(1);
        await SweepAsync(at);
        var revoked = _azoa.Mandates.Keys.Single();
        _azoa.SetStatus("Revoked");

        await SweepAsync(at + AfterLease);
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);

        var service = Service();
        (await service.RearmAsync("alloc-1", [], "operator", "why")).Refusal.Should().Be(ReleaseMandateRearm.MandateIdsRequired);
        (await service.RearmAsync("alloc-1", [revoked], null, "why")).Refusal.Should().Be(ReleaseMandateRearm.AcknowledgerRequired);
        (await service.RearmAsync("alloc-1", [revoked], "nobody", "why")).Refusal.Should().Be(ReleaseMandateRearm.AcknowledgerRequired);
        (await service.RearmAsync("alloc-1", [revoked], "operator", "  ")).Refusal.Should().Be(ReleaseMandateRearm.ReasonRequired);
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);

        (await service.RearmAsync("alloc-1", [revoked], "operator", "Owner revoked it on purpose; offering again")).Rearmed.Should().BeTrue();
        await using (var db = NewContext())
        {
            var acknowledgement = await db.ReleaseMandateAcknowledgements.SingleAsync();
            (acknowledgement.mandateId, acknowledgement.tokenAllocationId, acknowledgement.acknowledgedByUserId, acknowledgement.note)
                .Should().Be((revoked, "alloc-1", "operator", "Owner revoked it on purpose; offering again"));
        }

        await SweepAsync(at + AfterLease * 3);
        _azoa.Offers.Should().HaveCount(2);
        (await AttemptsAsync()).Single().requestKey.Should().NotBe(JsonDocument.Parse(_azoa.Offers[0]).RootElement.GetProperty("requestId").GetGuid().ToString("N"));
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task RearmNeverResetsAWindowByDefaultAndRefusesAnIdAcknowledgedElsewhere()
    {
        await AddAsync(Allocation("alloc-2", Window));
        await using (var db = NewContext())
        {
            await db.Users.Where(user => user.id == "worker").ExecuteUpdateAsync(set => set.SetProperty(user => user.azoaWalletAddress, "SOMEONEELSESWALLET"));
            db.ReleaseMandateAcknowledgements.Add(new ReleaseMandateAcknowledgement
            {
                id = "ack-elsewhere", tokenAllocationId = "alloc-2", mandateId = "shared", acknowledgedByUserId = "operator", acknowledgedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        await SweepAsync(Window.AddMinutes(1));
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview, "the wallet mismatch stops the window");

        var service = Service();
        (await service.RearmAsync("alloc-1", null, "operator", "retry")).Refusal.Should().Be(ReleaseMandateRearm.MandateIdsRequired);
        (await service.RearmAsync("alloc-1", ["shared"], "operator", "retry")).Refusal.Should().Be(ReleaseMandateRearm.AcknowledgedElsewhere);
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
    }

    [PostgresFact]
    public async Task ActiveMandatePastItsExpiryWithNoOperationIsExpiredNotAReviewCase()
    {
        var at = Window.AddMinutes(1);
        await SweepAsync(at);
        _azoa.LazyExpiry = false;

        await SweepAsync(Window.AddDays(31));

        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.PENDING);
        _azoa.Offers.Should().HaveCount(2, "the lapsed mandate cannot execute, so the window is offered again");
        _azoa.Mandates.Values.Count(mandate => mandate.Status == "Active").Should().Be(1);
    }

    [PostgresFact]
    public async Task ListedMandateWithAnUnrecognisedStatusNeverLeadsToANewOfferWhilePolling()
    {
        var at = Window.AddMinutes(1);
        await SweepAsync(at);
        _azoa.SetStatus("Suspended");

        await SweepAsync(at + AfterLease);

        _azoa.Offers.Should().ContainSingle("an unknown status is never permission to offer");
        var attempt = (await AttemptsAsync()).Single();
        attempt.state.Should().Be(ReleaseMandateAttemptState.UNKNOWN);
        attempt.failureCode.Should().Be("MANDATE_STATUS_UNRECOGNISED");
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task ListedMandateWithAnUnrecognisedStatusNeverLeadsToANewOfferWhenRetryingAnUnansweredAccept()
    {
        var at = Window.AddMinutes(1);
        _azoa.TimeOutNextAccept = true;
        await SweepAsync(at);
        _azoa.SetStatus("Suspended");

        await SweepAsync(at + AfterLease);

        _azoa.Offers.Should().ContainSingle();
        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.UNKNOWN);
    }

    [PostgresFact]
    public async Task ActiveUnexpiredMandateBlocksASecondOfferWhenRetryingAnUnansweredAccept()
    {
        var at = Window.AddMinutes(1);
        _azoa.TimeOutNextAccept = true;
        await SweepAsync(at);

        await SweepAsync(at + AfterLease);

        _azoa.Offers.Should().ContainSingle("the live mandate is adopted, not offered over");
        _azoa.Mandates.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task ExpiredMandateIsReOfferedInTheNextPeriodWithAFreshRequest()
    {
        await SweepAsync(Window.AddMinutes(1));
        var firstKey = (await AttemptsAsync()).Single().requestKey;

        await SweepAsync(Window.AddDays(31));

        _azoa.Offers.Should().HaveCount(2);
        (await AttemptsAsync()).Single().requestKey.Should().NotBe(firstKey);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task OldMaturedWindowIsNotOfferedAlreadyExpired()
    {
        var now = Window.AddDays(100);
        await SweepAsync(now);

        var expiresAt = JsonDocument.Parse(_azoa.Offers.Single()).RootElement.GetProperty("terms").GetProperty("expiresAt").GetDateTimeOffset();
        expiresAt.Should().BeAfter(now.AddDays(1));
        (await AttemptsAsync()).Single().expiresAt!.Value.Should().Be(expiresAt.UtcDateTime);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task LongSweepGivesLateClaimsAFullLease()
    {
        await AddAsync(Allocation("alloc-2", Window.AddMinutes(5)));
        _azoa.AdvanceClockOnFirstOffer = TimeSpan.FromMinutes(20);
        var start = Window.AddMinutes(10);

        (await SweepAsync(start)).Claimed.Should().Be(2);
        var second = await SweepAsync(start + ReleaseMandateService.ClaimLease + TimeSpan.FromMinutes(1));

        second.Claimed.Should().Be(0, "every row is backed off from when its own attempt finished");
    }

    [PostgresFact]
    public async Task NodeWithoutLiabilityTermsIsPermanentSoItGoesToReviewWithNoOffer()
    {
        _azoa.ExposeHoldTerms = false;
        var sweep = await SweepAsync(Window.AddMinutes(1));

        sweep.NeedsReview.Should().Be(1);
        _azoa.Offers.Should().BeEmpty();
        (await AttemptsAsync()).Single().failureCode.Should().Be("LIABILITY_TERMS_UNAVAILABLE");
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
    }

    [PostgresFact]
    public async Task HoldForAnotherBeneficiaryIsPermanentSoItGoesToReviewWithNoOffer()
    {
        _azoa.BeneficiaryOverride = Guid.NewGuid();
        await SweepAsync(Window.AddMinutes(1));

        _azoa.Offers.Should().BeEmpty();
        (await AttemptsAsync()).Single().failureCode.Should().Be("HOLD_MISMATCH");
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
    }

    [PostgresFact]
    public async Task HoldQuantityThatIsNotTheAllocationsGoesToReviewWithNoOffer()
    {
        _azoa.HoldQuantity = "10"; // the whole-unit number: a genuine mismatch, not the base-unit amount
        await SweepAsync(Window.AddMinutes(1));

        _azoa.Offers.Should().BeEmpty();
        (await AttemptsAsync()).Single().failureCode.Should().Be("QUANTITY_MISMATCH");
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
    }

    [PostgresFact]
    public async Task RefusalsStopAtTheAttemptCapAndMakeNoFurtherCall()
    {
        _azoa.AlwaysRefuseOffer = (HttpStatusCode.Conflict, "HOLD_BUSY");
        var limits = new ReleaseMandateLimits(3, 1000, 24);
        var at = Window.AddMinutes(1);
        for (var round = 0; round < 3; round++)
            await SweepAsync(at + AfterLease * round, Service(limits: limits));

        var attempt = (await AttemptsAsync()).Single();
        attempt.state.Should().Be(ReleaseMandateAttemptState.NEEDS_REVIEW);
        attempt.failureCode.Should().Be("ATTEMPTS_EXHAUSTED");
        attempt.attemptCount.Should().Be(3);
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);

        await SweepAsync(at + AfterLease * 6, Service(limits: limits));
        _azoa.Offers.Should().HaveCount(3, "past the cap nothing is sent");
    }

    [PostgresFact]
    public async Task RearmGivesACappedWindowAFreshBudget_TheNextSweepOffersUnderANewRequestId()
    {
        _azoa.AlwaysRefuseOffer = (HttpStatusCode.Conflict, "HOLD_BUSY");
        var limits = new ReleaseMandateLimits(3, 1000, 24);
        var at = Window.AddMinutes(1);
        for (var round = 0; round < 3; round++)
            await SweepAsync(at + AfterLease * round, Service(limits: limits));
        (await AttemptsAsync()).Single().attemptCount.Should().Be(3);
        var spentRequest = (await AttemptsAsync()).Single().requestKey;
        _azoa.Offers.Should().HaveCount(3);

        _azoa.AlwaysRefuseOffer = null;
        (await Service(limits: limits).RearmAsync("alloc-1", ["checked-on-the-node"], "operator", "Node shows nothing live; busy hold cleared")).Rearmed.Should().BeTrue();
        (await AttemptsAsync()).Single().attemptCount.Should().Be(0);

        await SweepAsync(at + AfterLease * 6, Service(limits: limits));

        _azoa.Offers.Should().HaveCount(4, "a re-armed window sends again instead of only reading");
        var attempt = (await AttemptsAsync()).Single();
        attempt.attemptCount.Should().Be(1);
        attempt.requestKey.Should().NotBe(spentRequest, "re-arm never replays the spent request");
        JsonDocument.Parse(_azoa.Offers[3]).RootElement.GetProperty("requestId").GetGuid().ToString("N").Should().Be(attempt.requestKey);
        (await StateAsync()).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task SweepStopsAtItsNodeCallBudgetAndLeavesTheRestUntouched()
    {
        await AddAsync(Allocation("alloc-2", Window.AddDays(1)));
        await AddAsync(Allocation("alloc-3", Window.AddDays(2)));
        var at = Window.AddDays(3);

        var first = await SweepAsync(at, Service(limits: new ReleaseMandateLimits(20, 4, 24)));

        first.Claimed.Should().Be(1, "one row spends the whole budget");
        (await AttemptsAsync("alloc-2")).Should().BeEmpty();
        (await AttemptsAsync("alloc-3")).Should().BeEmpty();
        (await StateAsync("alloc-2")).Should().Be(AzoaHoldStates.Held);

        await SweepAsync(at + AfterLease, Service());
        (await StateAsync("alloc-2")).Should().Be(ReleaseMandateStates.Active);
        (await StateAsync("alloc-3")).Should().Be(ReleaseMandateStates.Active);
    }

    [PostgresFact]
    public async Task StartedReleaseThatNeverFinishesGoesToReviewAfterTheLimitWithAnOperatorMessage()
    {
        var at = Window.AddMinutes(1);
        await SweepAsync(at);
        _azoa.StartOperation("operation-stuck");

        await SweepAsync(Window.AddHours(2));
        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.PENDING, "still inside the limit");

        await SweepAsync(Window.AddHours(25));
        var attempt = (await AttemptsAsync()).Single();
        attempt.state.Should().Be(ReleaseMandateAttemptState.NEEDS_REVIEW);
        attempt.failureCode.Should().Be("OPERATION_STUCK");
        attempt.lastFailureMessage.Should().Contain("contact the operator");
        (await StateAsync()).Should().Be(ReleaseMandateStates.NeedsReview);
    }

    [PostgresFact]
    public async Task OperationOnALateAcceptedMandateIsNotStuckUntilALimitAfterItWasFirstSeenActive()
    {
        var at = Window.AddDays(3);
        await SweepAsync(at);
        _azoa.StartOperation("operation-late");

        await SweepAsync(at + AfterLease);
        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.PENDING, "three days after the window is not three days in flight");

        await SweepAsync(at + TimeSpan.FromHours(25));
        (await AttemptsAsync()).Single().failureCode.Should().Be("OPERATION_STUCK");
    }

    [PostgresFact]
    public async Task AcceptThatTimesOutAtTheCeilingStopsSendingButAdoptsTheMandateFoundCompletedOnTheNode()
    {
        var limits = new ReleaseMandateLimits(1, 1000, 24, TimeSpan.FromSeconds(1));
        var at = Window.AddMinutes(1);
        _azoa.TimeOutNextAccept = true;
        await SweepAsync(at, Service(limits: limits));

        var parked = (await AttemptsAsync()).Single();
        parked.state.Should().Be(ReleaseMandateAttemptState.UNKNOWN, "the mandate may be live: not parked");
        parked.failureCode.Should().Be("ATTEMPTS_EXHAUSTED");
        parked.lastFailureMessage.Should().Contain("may be live on the node");
        var posts = _azoa.Calls.Count(call => call.StartsWith("POST"));

        _azoa.Complete("operation-found");
        await SweepAsync(at.AddHours(1), Service(limits: limits));
        _azoa.Calls.Count(call => call.StartsWith("POST")).Should().Be(posts, "a capped attempt reads and never sends");
        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.UNKNOWN, "reconciliation is backed off for hours");

        await SweepAsync(at.AddHours(7), Service(limits: limits));

        _azoa.Calls.Count(call => call.StartsWith("POST")).Should().Be(posts);
        var adopted = (await AttemptsAsync()).Single();
        adopted.state.Should().Be(ReleaseMandateAttemptState.RELEASED);
        adopted.nodeReceiptReference.Should().Be("operation-found");
        (await StateAsync()).Should().Be(ReleaseMandateStates.Released);
    }

    [PostgresFact]
    public async Task AtTheCeilingAnAmbiguousReadNeverResumesSendingEvenWhenTheNodeLaterFreesTheHold()
    {
        var limits = new ReleaseMandateLimits(1, 1000, 24, TimeSpan.FromSeconds(1));
        var at = Window.AddMinutes(1);
        _azoa.TimeOutNextAccept = true;
        await SweepAsync(at, Service(limits: limits));
        var posts = _azoa.Calls.Count(call => call.StartsWith("POST"));

        _azoa.SetStatus("Suspended");
        await SweepAsync(at.AddHours(7), Service(limits: limits));
        (await AttemptsAsync()).Single().failureCode.Should().Be("MANDATE_STATUS_UNRECOGNISED", "the read ended with a different code");

        _azoa.SetStatus("Expired");
        await SweepAsync(at.AddHours(14), Service(limits: limits));

        _azoa.Calls.Count(call => call.StartsWith("POST")).Should().Be(posts, "past the ceiling the row only reads, whatever the last code was");
        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.UNKNOWN);
    }

    [PostgresFact]
    public async Task CappedAttemptWithNoMandateOnTheNodeKeepsReadingThenReviewsOnlyOnceTheRequestExpired()
    {
        var limits = new ReleaseMandateLimits(1, 1000, 24, TimeSpan.FromSeconds(1));
        var at = Window.AddMinutes(1);
        _azoa.TimeOutWindows.Add(Window);
        await SweepAsync(at, Service(limits: limits));
        var posts = _azoa.Calls.Count(call => call.StartsWith("POST"));

        await SweepAsync(at.AddHours(7), Service(limits: limits));
        (await AttemptsAsync()).Single().state.Should().Be(ReleaseMandateAttemptState.UNKNOWN);

        await SweepAsync(Window.AddDays(31), Service(limits: limits));
        var reviewed = (await AttemptsAsync()).Single();
        reviewed.state.Should().Be(ReleaseMandateAttemptState.NEEDS_REVIEW);
        reviewed.failureCode.Should().Be("ATTEMPTS_EXHAUSTED");
        _azoa.Calls.Count(call => call.StartsWith("POST")).Should().Be(posts, "nothing was ever sent after the ceiling");
    }

    [PostgresFact]
    public async Task OnlyTheCurrentWindowsAttemptIsEverCompletedOrRearmed()
    {
        await using (var db = NewContext())
        {
            db.ReleaseMandateAttempts.Add(new ReleaseMandateAttempt
            {
                id = "older", tokenAllocationId = "alloc-1", holdId = "older-window", windowKey = "older-window-key", requestKey = "older-key",
                state = ReleaseMandateAttemptState.RELEASED, attemptCount = 1, mandateId = "older-mandate", nodeReceiptReference = "older-operation",
                createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var at = Window.AddMinutes(1);
        await SweepAsync(at);
        var mandate = _azoa.Mandates.Keys.Single();
        _azoa.SetStatus("Revoked");
        await SweepAsync(at + AfterLease);
        (await Service().RearmAsync("alloc-1", [mandate], "operator", "Owner revoked on the node")).Rearmed.Should().BeTrue();

        await using var check = NewContext();
        var older = await check.ReleaseMandateAttempts.AsNoTracking().SingleAsync(row => row.id == "older");
        (older.state, older.mandateId, older.requestKey, older.failureCode).Should().Be((ReleaseMandateAttemptState.RELEASED, "older-mandate", "older-key", (string?)null));
        (await check.ReleaseMandateAttempts.AsNoTracking().SingleAsync(row => row.id != "older")).failureCode.Should().Be("REARMED");
    }

    [PostgresFact]
    public async Task ExpiredMandateAtAcceptIsRebuiltUnderANewRequestIdEvenWithIdenticalTerms()
    {
        var at = Window.AddMinutes(1);
        _azoa.RefuseNextAccept = (HttpStatusCode.BadRequest, "MANDATE_EXPIRED");
        await SweepAsync(at);
        var refused = (await AttemptsAsync()).Single();
        refused.failureCode.Should().Be("MANDATE_EXPIRED");

        await SweepAsync(at + AfterLease);

        (await AttemptsAsync()).Single().requestKey.Should().NotBe(refused.requestKey);
        _azoa.Mandates.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task AWorkerWhoseLeaseWasTakenOverCanNeitherRecordIntentNorComplete()
    {
        var store = new EfReleaseMandateStore(NewContext(), Options.Create(new AzoaSettings { ChainType = "Algorand" }));
        var at = Window.AddMinutes(1);
        var workerA = await store.TryClaimAsync("alloc-1", at, TimeSpan.FromSeconds(1));
        workerA.Should().NotBeNull();
        await Task.Delay(1600);

        var other = new EfReleaseMandateStore(NewContext(), Options.Create(new AzoaSettings { ChainType = "Algorand" }));
        var workerB = await other.TryClaimAsync("alloc-1", at.AddHours(1), ReleaseMandateService.ClaimLease);
        workerB.Should().NotBeNull("the first lease ran out");
        var intentB = new ReleaseMandateIntent(Guid.NewGuid().ToString("N"), at.AddDays(30), "hash-b");
        await other.RecordIntentAsync(workerB!.Order.Attempt.Id, workerB.Order.Attempt.LeaseToken, intentB);

        var stale = workerA!.Order.Attempt;
        await FluentActions.Awaiting(() => store.RecordIntentAsync(stale.Id, stale.LeaseToken,
                new ReleaseMandateIntent(Guid.NewGuid().ToString("N"), at.AddDays(30), "hash-a")))
            .Should().ThrowAsync<ReleaseMandateLeaseLostException>();
        (await store.CompleteAsync("alloc-1", stale.Id, stale.LeaseToken, ReleaseMandateStates.Pending, ReleaseMandateStates.Released, at, true,
            new(ReleaseMandateAttemptState.RELEASED, "m", "op", null, null, null))).Should().BeFalse();

        var row = (await AttemptsAsync()).Single();
        (row.requestKey, row.requestPayloadHash, row.state).Should().Be((intentB.RequestKey, "hash-b", ReleaseMandateAttemptState.PENDING));
        (await StateAsync()).Should().Be(ReleaseMandateStates.Pending);
    }

    [PostgresFact]
    public async Task AnExpiredLeaseAloneRefusesIntentAndCompletion()
    {
        var store = new EfReleaseMandateStore(NewContext(), Options.Create(new AzoaSettings { ChainType = "Algorand" }));
        var claim = await store.TryClaimAsync("alloc-1", Window.AddMinutes(1), TimeSpan.FromSeconds(1));
        await Task.Delay(1600);

        var attempt = claim!.Order.Attempt;
        await FluentActions.Awaiting(() => store.RecordIntentAsync(attempt.Id, attempt.LeaseToken,
                new ReleaseMandateIntent(Guid.NewGuid().ToString("N"), Window.AddDays(30), "hash")))
            .Should().ThrowAsync<ReleaseMandateLeaseLostException>();
        (await store.CompleteAsync("alloc-1", attempt.Id, attempt.LeaseToken, ReleaseMandateStates.Pending, ReleaseMandateStates.NeedsReview,
            Window, true, new(ReleaseMandateAttemptState.NEEDS_REVIEW, null, null, "X", null, null))).Should().BeFalse();
        (await AttemptsAsync()).Single().requestPayloadHash.Should().BeNull();
    }

    [PostgresFact]
    public async Task TwoWorkersRacingCreateOneMandate()
    {
        var reads = new ClaimReadBarrier();
        var at = Window.AddMinutes(1);
        _clock.Set(at);
        await using var first = NewContext(reads.First);
        await using var second = NewContext(reads.Second);

        await Task.WhenAll(
            Task.Run(() => Service(context: first).SweepAsync(at)),
            Task.Run(() => Service(context: second).SweepAsync(at)));

        _azoa.Offers.Should().ContainSingle();
        _azoa.Mandates.Should().ContainSingle();
        (await AttemptsAsync()).Should().ContainSingle().Which.attemptCount.Should().Be(1);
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

        await SweepAsync(Window.AddMinutes(1), Service(pageSize: 10, maximumPerRun: 10));

        _azoa.Offers.Should().ContainSingle();
        (await StateAsync("alloc-1")).Should().Be(ReleaseMandateStates.Active);
        (await StateAsync("gated-00")).Should().Be(AzoaHoldStates.Held);
    }

    [PostgresFact]
    public async Task CandidateListSkipsLeasedBackedOffAndFinishedAttempts()
    {
        var store = new EfReleaseMandateStore(NewContext(), Options.Create(new AzoaSettings()));
        (await store.ListCandidatesAsync(Window.AddMinutes(-1), null, 10)).Should().BeEmpty("the window has not matured");
        (await store.ListCandidatesAsync(Window.AddMinutes(1), null, 10)).Should().ContainSingle("never tried");

        var at = Window.AddMinutes(1);
        await SweepAsync(at);
        (await store.ListCandidatesAsync(at.AddMinutes(1), null, 10)).Should().BeEmpty("an accepted mandate is polled one lease later");
        (await store.ListCandidatesAsync(at + AfterLease, null, 10)).Should().ContainSingle();

        await using (var db = NewContext())
            await db.ReleaseMandateAttempts.ExecuteUpdateAsync(set => set.SetProperty(row => row.state, ReleaseMandateAttemptState.RELEASED));
        (await store.ListCandidatesAsync(at + AfterLease, null, 10)).Should().BeEmpty("a released attempt leaves the queue");
    }

    [PostgresFact]
    public async Task ConflictingRowsGoToReviewLeaveTheQueueAndALaterRowIsReleased()
    {
        for (var index = 0; index < 3; index++)
        {
            await AddAsync(Allocation($"conflict-{index}", Window.AddDays(-3 + index)));
            _azoa.ConflictWindows.Add(Window.AddDays(-3 + index));
        }

        var at = Window.AddMinutes(1);
        await SweepAsync(at);
        await SweepAsync(at + AfterLease);
        await SweepAsync(at + AfterLease + AfterLease);

        (await StateAsync("alloc-1")).Should().Be(ReleaseMandateStates.Active);
        foreach (var index in Enumerable.Range(0, 3))
            (await StateAsync($"conflict-{index}")).Should().Be(ReleaseMandateStates.NeedsReview);
        _azoa.Offers.Should().HaveCount(7, "one offer for the healthy window and two for each conflicting one, then they stop");
    }

    [PostgresFact]
    public async Task AmbiguousRowIsRetriedAfterBackoffWithoutBlockingOthers()
    {
        await AddAsync(Allocation("stuck", Window.AddDays(-1)));
        _azoa.TimeOutWindows.Add(Window.AddDays(-1));

        var at = Window.AddMinutes(1);
        await SweepAsync(at, Service(pageSize: 1, maximumPerRun: 2));
        (await StateAsync("stuck")).Should().Be(ReleaseMandateStates.Pending);
        (await StateAsync("alloc-1")).Should().Be(ReleaseMandateStates.Active);

        await SweepAsync(at.AddMinutes(1), Service(pageSize: 1, maximumPerRun: 2));
        _azoa.Offers.Should().HaveCount(2, "the stuck row is inside its backoff");

        await SweepAsync(at + AfterLease, Service(pageSize: 1, maximumPerRun: 2));
        _azoa.Offers.Should().HaveCount(3, "after its backoff the stuck row is retried");
        (await AttemptsAsync("stuck")).Single().state.Should().Be(ReleaseMandateAttemptState.UNKNOWN);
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

    /// <summary>Runs one sweep with the test clock (and so the fake node's clock) at <paramref name="at"/>.</summary>
    private Task<ReleaseMandateSweep> SweepAsync(DateTimeOffset at, ReleaseMandateService? service = null)
    {
        _clock.Set(at);
        return (service ?? Service()).SweepAsync(at);
    }

    private ReleaseMandateService Service(ReleaseMandateSwitch? releaseSwitch = null, ArdaNovaDbContext? context = null,
        int pageSize = 50, int maximumPerRun = 200, ReleaseMandateLimits? limits = null)
    {
        limits ??= new ReleaseMandateLimits(20, 1000, 24, TimeSpan.FromSeconds(1));
        var settings = Options.Create(new AzoaSettings { TenantId = Tenant.ToString(), ChainType = "Algorand" });
        var http = new HttpClient(_azoa) { BaseAddress = new Uri("https://azoa.test") };
        var terms = new ReleaseMandateTerms("ALGO", 6, "2000", "0", "0", 30);
        var client = new AzoaReleaseMandateClient(http, NullLogger<AzoaReleaseMandateClient>.Instance, settings, terms, limits);
        return new ReleaseMandateService(releaseSwitch ?? new ReleaseMandateSwitch(true),
            new EfReleaseMandateStore(context ?? NewContext(), settings), [client], NullLogger<ReleaseMandateService>.Instance,
            _clock, pageSize, maximumPerRun, limits);
    }

    private async Task<string?> StateAsync(string id = "alloc-1")
    {
        await using var db = NewContext();
        return (await db.TokenAllocations.AsNoTracking().SingleAsync(row => row.id == id)).workerHoldState;
    }

    private async Task<List<ReleaseMandateAttempt>> AttemptsAsync(string id = "alloc-1")
    {
        await using var db = NewContext();
        return await db.ReleaseMandateAttempts.AsNoTracking().Where(row => row.tokenAllocationId == id).ToListAsync();
    }

    private ArdaNovaDbContext NewContext(IInterceptor? interceptor = null)
    {
        var builder = new DbContextOptionsBuilder<ArdaNovaDbContext>(_options!);
        if (interceptor is not null) builder.AddInterceptors(interceptor);
        return new ArdaNovaDbContext(builder.Options);
    }

    /// <summary>A clock the test sets and the fake node reads.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.Parse("2026-12-01T00:00:00Z");
        public void Set(DateTimeOffset value) => _now = value;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    /// <summary>Stands in for the process dying: not an exception the transport catches.</summary>
    private sealed class ProcessCrash : Exception;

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

    private sealed class FakeMandate(string recordId, DateTimeOffset notBefore, DateTimeOffset expiresAt)
    {
        public string RecordId { get; } = recordId;
        public DateTimeOffset NotBefore { get; } = notBefore;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public string Status { get; set; } = "Active";
        public string? OperationId { get; set; }
    }

    private sealed class FakeHold
    {
        public long Version = FakeAzoa.InitialVersion;
        public string? ActiveMandateId;
    }

    private sealed record FakeOffer(string Id, string Body, string RequestHash, long HoldVersion, DateTimeOffset QuoteExpiresAt);

    /// <summary>
    /// AZOA main a4c25b4e at the HTTP edge. Copied behaviours, with the node source they come from:
    /// offer replay by (actor, tenant, requestId) with identical bytes else IMMUTABLE_CONFLICT (HoldReleaseMandateService.cs:25-32, Helpers/HoldReleaseMandateIdentity.cs:10);
    /// hold checks HOLD_NOT_RELEASABLE / HOLD_BUSY / TERMS_CHANGED (cs:39-40, 138-145);
    /// RECIPIENT_MISMATCH (cs:44-45); QUOTE_UNAVAILABLE (cs:53-57); MANDATE_EXPIRED (cs:58-59);
    /// WINDOW_NOT_OPEN / COSTS_EXCEED_MAXIMUM / TERMS_CHANGED for bad terms (cs:147-158);
    /// accept replay returns the original mandate (cs:74-79) and refusals name their cause (cs:93-111);
    /// activation bumps the hold version (Services/Hold/AGENTS.md §offer-inputs);
    /// status mapping 409/503/400 (cs:188-193) and the body shape the controller returns (Controllers/HoldReleaseMandatesController.cs:77-81);
    /// the owner list filter and lazy expiry (Services/Hold/HoldReleaseMandateService.Management.cs:39-54, cs:121-135, AGENTS.md §mandate-expiry);
    /// a mandate is offer id (cs:25). The quote lifetime and mandate id format are the fake's own.
    /// </summary>
    private sealed class FakeAzoa(ManualClock clock) : HttpMessageHandler
    {
        public const long InitialVersion = 3;
        public const string DefinitionHash = "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";
        public const string WorkerAddress = "WORKERWALLETADDRESS";
        public static readonly TimeSpan QuoteLife = TimeSpan.FromMinutes(20);
        private const long QuotedNetworkFee = 1000;

        private readonly ConcurrentQueue<string> _calls = new();
        public readonly List<string> Offers = [];
        public readonly ConcurrentDictionary<string, FakeMandate> Mandates = new();
        private readonly ConcurrentDictionary<Guid, FakeOffer> _offers = new();
        private readonly ConcurrentDictionary<string, FakeHold> _holds = new();
        public (HttpStatusCode Status, string Code)? AlwaysRefuseOffer, RefuseNextAccept;
        public Guid? BeneficiaryOverride;
        // Holds are opened at tokenAmount x 10^6 (ProjectTokenService.BaseUnitsOf), so the 10-unit allocation is 10,000,000 base units.
        public string HoldQuantity = "10000000";
        public bool TimeOutNextOffer, TimeOutNextAccept, CrashOnNextOffer, ExposeHoldTerms = true, LazyExpiry = true, BumpHoldVersionBeforeNextOffer;
        public (HttpStatusCode Status, string? Code, string Message)? RefuseNextOffer;
        public TimeSpan? AdvanceClockOnFirstOffer, AdvanceClockAfterOffer;
        public readonly HashSet<DateTimeOffset> ConflictWindows = [], TimeOutWindows = [];
        public IReadOnlyList<string> Calls => _calls.ToList();

        public void Complete(string operationId)
        {
            foreach (var (id, mandate) in Mandates)
            {
                mandate.Status = "Completed";
                mandate.OperationId = operationId;
                _holds[mandate.RecordId].ActiveMandateId = null;
            }
        }

        public void StartOperation(string operationId)
        {
            foreach (var (_, mandate) in Mandates) mandate.OperationId = operationId;
        }

        public void SetStatus(string status)
        {
            foreach (var (_, mandate) in Mandates)
            {
                mandate.Status = status;
                if (status != "Active") _holds[mandate.RecordId].ActiveMandateId = null;
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            _calls.Enqueue($"{request.Method} {request.RequestUri.PathAndQuery}");
            if (request.Method == HttpMethod.Get && path == "/api/hold-commands/reserve-assets")
                return Ok(new[] { new { asset = Asset } });
            if (request.Method == HttpMethod.Get && path.StartsWith("/api/hold-commands/liabilities/"))
            {
                var hold = Hold(path[path.LastIndexOf('/')..].TrimStart('/'));
                return Ok(new
                {
                    holdRecordId = path[path.LastIndexOf('/')..].TrimStart('/'),
                    holdId = "window", asset = Asset, quantityBaseUnits = HoldQuantity, state = "Held",
                    beneficiaryUserId = BeneficiaryOverride ?? WorkerAvatar, activeReleaseMandateId = hold.ActiveMandateId,
                    releaseNotBefore = (DateTimeOffset?)null,
                    version = ExposeHoldTerms ? hold.Version : (long?)null,
                    definitionHash = ExposeHoldTerms ? DefinitionHash : null,
                });
            }

            if (request.Method == HttpMethod.Get && path == "/api/hold-release-mandates")
                return List(System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["holdRecordId"]);
            if (request.Method == HttpMethod.Post && path == "/api/hold-release-mandates/offers")
                return Offer(body!);
            if (request.Method == HttpMethod.Post && path == "/api/hold-release-mandates/accept")
                return Accept(body!);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private HttpResponseMessage List(string? holdRecordId)
        {
            foreach (var mandate in Mandates.Values.Where(item => LazyExpiry && item.Status == "Active" && item.OperationId is null && item.ExpiresAt <= clock.GetUtcNow()))
            {
                mandate.Status = "Expired";
                _holds[mandate.RecordId].ActiveMandateId = null;
            }

            var items = Mandates.Where(pair => holdRecordId is null || pair.Value.RecordId == holdRecordId).Select(pair => View(pair.Key, pair.Value)).ToArray();
            return Ok(new { items, nextOffset = (int?)null });
        }

        private HttpResponseMessage Offer(string body)
        {
            lock (Offers) Offers.Add(body);
            var root = JsonDocument.Parse(body).RootElement;
            var terms = root.GetProperty("terms");
            var notBefore = terms.GetProperty("notBefore").GetDateTimeOffset();
            if (CrashOnNextOffer) { CrashOnNextOffer = false; lock (Offers) Offers.RemoveAt(Offers.Count - 1); throw new ProcessCrash(); }
            if (AdvanceClockOnFirstOffer is { } advance) { AdvanceClockOnFirstOffer = null; clock.Advance(advance); }
            if (AlwaysRefuseOffer is { } always) return Refuse(always.Status, always.Code, "Refused.");
            if (RefuseNextOffer is { } refusal) { RefuseNextOffer = null; return Refuse(refusal.Status, refusal.Code, refusal.Message); }
            if (TimeOutWindows.Contains(notBefore)) throw new TaskCanceledException("timeout");
            var requestId = root.GetProperty("requestId").GetGuid();
            if (ConflictWindows.Contains(notBefore)) return Refuse("IMMUTABLE_CONFLICT", "This original mandate request has different immutable terms.");
            if (_offers.TryGetValue(requestId, out var original))
                return original.Body == body
                    ? Ok(new { id = original.Id, requestHash = original.RequestHash })
                    : Refuse("IMMUTABLE_CONFLICT", "This original mandate request has different immutable terms.");

            var recordId = terms.GetProperty("holdRecordId").GetString()!;
            var hold = Hold(recordId);
            if (BumpHoldVersionBeforeNextOffer) { BumpHoldVersionBeforeNextOffer = false; hold.Version++; }
            if (hold.ActiveMandateId is not null && Mandates.TryGetValue(hold.ActiveMandateId, out var active) && active.Status == "Active"
                && active.OperationId is null && active.ExpiresAt <= clock.GetUtcNow())
            {
                active.Status = "Expired";
                hold.ActiveMandateId = null;
            }

            if (hold.ActiveMandateId is not null) return Refuse("HOLD_BUSY", "Another command or mandate is active on this hold.");
            if (hold.Version != root.GetProperty("holdVersion").GetInt64()) return Refuse("TERMS_CHANGED", "The hold changed since it was read.");
            var recipient = terms.GetProperty("recipient");
            if (recipient.GetProperty("id").GetGuid() != WorkerWallet || recipient.GetProperty("address").GetString() != WorkerAddress)
                return Refuse("RECIPIENT_MISMATCH", "The recipient wallet is not the beneficiary's wallet.");
            if (terms.GetProperty("expiresAt").GetDateTimeOffset() <= clock.GetUtcNow()) return Refuse("MANDATE_EXPIRED", "The mandate's own expiry has passed.");
            if (terms.GetProperty("definitionHash").GetString() != DefinitionHash) return Refuse("TERMS_CHANGED", "The terms do not match the stored hold.");
            if (long.Parse(terms.GetProperty("maximumCosts").GetProperty("networkFeeBaseUnits").GetString()!) < QuotedNetworkFee)
                return Refuse("COSTS_EXCEED_MAXIMUM", "Current custody costs exceed the stated maximum costs.");

            var offer = new FakeOffer("node-mandate-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(requestId.ToByteArray()))[..16].ToLowerInvariant(),
                body, "hash-" + requestId.ToString("N"), hold.Version, clock.GetUtcNow() + QuoteLife);
            _offers[requestId] = offer;
            if (TimeOutNextOffer) { TimeOutNextOffer = false; throw new TaskCanceledException("timeout"); }
            if (AdvanceClockAfterOffer is { } after) { AdvanceClockAfterOffer = null; clock.Advance(after); }
            return Ok(new { id = offer.Id, requestHash = offer.RequestHash });
        }

        private HttpResponseMessage Accept(string body)
        {
            var accept = JsonDocument.Parse(body).RootElement;
            var id = accept.GetProperty("offerId").GetString()!;
            var requestHash = accept.GetProperty("requestHash").GetString();
            if (Mandates.TryGetValue(id, out var prior))
                return Ok(View(id, prior));
            var offer = _offers.Values.SingleOrDefault(item => item.Id == id);
            if (offer is null) return Refuse("NOT_FOUND", "The original disclosure was not found.");
            if (offer.RequestHash != requestHash) return Refuse("TERMS_CHANGED", "The disclosure hash does not match the saved offer.");
            if (RefuseNextAccept is { } refusal) { RefuseNextAccept = null; return Refuse(refusal.Status, refusal.Code, "Refused."); }
            var terms = JsonDocument.Parse(offer.Body).RootElement.GetProperty("terms");
            var recordId = terms.GetProperty("holdRecordId").GetString()!;
            var expiresAt = terms.GetProperty("expiresAt").GetDateTimeOffset();
            if (expiresAt <= clock.GetUtcNow()) return Refuse("MANDATE_EXPIRED", "The mandate's own expiry has passed.");
            if (offer.QuoteExpiresAt <= clock.GetUtcNow()) return Refuse("QUOTE_EXPIRED", "The disclosed cost quote expired; offer again.");
            var hold = Hold(recordId);
            if (hold.ActiveMandateId is not null) return Refuse("HOLD_BUSY", "Another command or mandate is active on this hold.");
            if (hold.Version != offer.HoldVersion) return Refuse("TERMS_CHANGED", "The exact mandate disclosure or current owner authority changed.");

            var mandate = new FakeMandate(recordId, terms.GetProperty("notBefore").GetDateTimeOffset(), expiresAt);
            Mandates[id] = mandate;
            hold.ActiveMandateId = id;
            hold.Version++;
            if (TimeOutNextAccept) { TimeOutNextAccept = false; throw new TaskCanceledException("timeout"); }
            return Ok(View(id, mandate));
        }

        private FakeHold Hold(string recordId) => _holds.GetOrAdd(recordId, _ => new FakeHold());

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

        private static HttpResponseMessage Refuse(string code, string message) => Refuse(StatusFor(code), code, message);

        // HoldMandateErrorCodes.Status (HoldReleaseMandateService.cs:188-193).
        private static HttpStatusCode StatusFor(string code) => code switch
        {
            "TERMS_CHANGED" or "HOLD_BUSY" or "IMMUTABLE_CONFLICT" => HttpStatusCode.Conflict,
            "QUOTE_UNAVAILABLE" => HttpStatusCode.ServiceUnavailable,
            _ => HttpStatusCode.BadRequest,
        };

        private static HttpResponseMessage Refuse(HttpStatusCode status, string? code, string message)
            => new(status) { Content = new StringContent(JsonSerializer.Serialize(new { isError = true, code, message }), Encoding.UTF8, "application/json") };
    }
}
