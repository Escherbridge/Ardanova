namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.DTOs;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Feed;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Application.Common.Results;
using ArdaNova.Infrastructure.Feed;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using TaskStatus = ArdaNova.Domain.Models.Enums.TaskStatus;

/// <summary>
/// S2: one card per object. Child events fold into their object's card as FeedActivity rows, state changes move
/// the card's state and (once per cooldown) its lastActivityAt, and the new kinds (member, proposal, product) are
/// carded under the same read gate. The clock is the faked edge; every source timestamp is set relative to it.
/// </summary>
public sealed partial class FeedProjectorFlowTests
{
    [PostgresFact]
    public async Task ClaimingThenCompletingATask_UpdatesOneCard_WritesTheActivities_AndBumpsOncePerCooldown()
    {
        var openedAt = Now();
        var taskId = await CreateTaskAsync("Hang the barn doors");
        await SetTaskTimesAsync(taskId, createdAt: openedAt, updatedAt: openedAt);

        (await RunCycleAsync()).Projected.Should().Be(1, "an open task earns its card");
        var card = await SubjectCardAsync(FeedSubjectKind.TASK, taskId);
        card.activityState.Should().Be("OPEN");
        card.activityCount.Should().Be(1);
        card.lastActivityAt.Should().BeCloseTo(openedAt, TimeSpan.FromSeconds(1));

        _clock.Advance(TimeSpan.FromHours(1));
        var claimedAt = Now();
        await using (var context = NewContext())
            Succeeded(await Tasks(context).AssignAsync(taskId, Teammate));
        await SetTaskTimesAsync(taskId, updatedAt: claimedAt);
        (await RunCycleAsync()).ActivitiesWritten.Should().Be(1);

        card = await SubjectCardAsync(FeedSubjectKind.TASK, taskId);
        card.activityState.Should().Be("CLAIMED");
        card.activityCount.Should().Be(2);
        card.lastActivityAt.Should().BeCloseTo(openedAt, TimeSpan.FromSeconds(1),
            "a second event inside the 6 h cooldown moves the state and the count, never the position");

        _clock.Advance(TimeSpan.FromHours(6));
        var completedAt = Now();
        await using (var context = NewContext())
            Succeeded(await Tasks(context).UpdateStatusAsync(taskId, TaskStatus.COMPLETED));
        await SetTaskTimesAsync(taskId, updatedAt: completedAt, completedAt: completedAt);
        (await RunCycleAsync()).ActivitiesWritten.Should().Be(1);

        card = await SubjectCardAsync(FeedSubjectKind.TASK, taskId);
        card.activityState.Should().Be("COMPLETED");
        card.activityCount.Should().Be(3);
        card.lastActivityAt.Should().BeCloseTo(completedAt, TimeSpan.FromSeconds(1), "the cooldown has passed, so this one bumps");
        card.authorId.Should().Be(Teammate, "finished work credits whoever did it");
        (await ActivitiesOfAsync(card.id)).Select(row => row.state).Should().Equal("OPEN", "CLAIMED", "COMPLETED");

        (await EnvelopesAsync()).Where(row => row.sourceId == taskId).Should().ContainSingle("one card per object");
        (await RunCycleAsync()).ActivitiesWritten.Should().Be(0);
        await using (var context = NewContext())
            await Cycle(context).BackfillAsync(dryRun: false);
        (await ActivitiesOfAsync(card.id)).Should().HaveCount(3, "reading the same transitions again, from the start, writes no second row");
        (await SubjectCardAsync(FeedSubjectKind.TASK, taskId)).activityCount.Should().Be(3);
    }

    [PostgresFact]
    public async Task AnOpenTask_GetsACard_AndAPublicHelpRequestFoldsIntoIt_WhileATeamOnlyAskStaysItsOwnCard()
    {
        var taskId = await CreateTaskAsync("Frame the east wall");
        var teamTaskId = await CreateTaskAsync("Price the roof");
        await SetTaskTimesAsync(taskId, createdAt: Now(), updatedAt: Now());
        await SetTaskTimesAsync(teamTaskId, createdAt: Now(), updatedAt: Now());
        var askId = await SeedAskAsync(taskId, PostVisibility.PUBLIC);
        var teamAskId = await SeedAskAsync(teamTaskId, PostVisibility.PROJECT_MEMBERS);

        var run = await RunCycleAsync();

        run.Projected.Should().Be(2, "both open tasks get a card");
        run.HelpAbsorbed.Should().Be(1, "only the public ask can be shown on a public card");
        var card = await SubjectCardAsync(FeedSubjectKind.TASK, taskId);
        (await ActivitiesOfAsync(card.id)).Should().Contain(row =>
            row.sourceKey == $"TASK:{taskId}:HELP_REQUESTED:{askId}" && row.kind == "HELP_REQUESTED" && row.actorId == Teammate);
        card.activityState.Should().Be("OPEN", "asking for help does not move the task");

        await using var context = NewContext();
        var strangerSees = await context.Posts.ReadableBy(Stranger)
            .Where(post => post.taskId == taskId || (post.subjectKind == FeedSubjectKind.TASK && post.subjectId == taskId))
            .ToListAsync();
        strangerSees.Should().ContainSingle("the help request is a flag on the task card, not a second card")
            .Which.id.Should().Be(card.id);
        (await context.Posts.AsNoTracking().SingleAsync(post => post.id == askId)).retractedAt.Should().NotBeNull(
            "withdrawn, never deleted: the asker's words stay in the row");
        (await context.Posts.AsNoTracking().SingleAsync(post => post.id == teamAskId)).retractedAt.Should().BeNull();

        var rerun = await RunCycleAsync();
        rerun.HelpAbsorbed.Should().Be(0);
        rerun.ActivitiesWritten.Should().Be(0);
    }

    [PostgresFact]
    public async Task AProjectsMilestoneFundingAndNewMember_FoldOntoItsOneCard()
    {
        await TouchProjectAsync(PublishedProjectId);
        (await RunCycleAsync()).Projected.Should().Be(1);
        var card = await SubjectCardAsync(FeedSubjectKind.PROJECT, PublishedProjectId);
        card.activityState.Should().Be("PUBLISHED");

        string milestoneId;
        await using (var context = NewContext())
        {
            milestoneId = Succeeded(await Milestones(context).CreateAsync(new CreateProjectMilestoneDto
            {
                ProjectId = PublishedProjectId,
                Title = "Foundation poured",
            })).Id;
            Succeeded(await Milestones(context).CompleteAsync(milestoneId));
            context.ProjectMembers.Add(new ProjectMember
            {
                id = "member-backer",
                projectId = PublishedProjectId,
                userId = Backer,
                role = ProjectRole.CONTRIBUTOR,
                joinedAt = Now(),
            });
            await context.SaveChangesAsync();
        }

        var run = await RunCycleAsync();

        run.Projected.Should().Be(0, "a milestone and a joining member never earn a card of their own");
        run.ActivitiesWritten.Should().Be(2);
        (await EnvelopesAsync()).Should().ContainSingle().Which.id.Should().Be(card.id);
        var history = await ActivitiesOfAsync(card.id);
        history.Select(row => row.sourceKey).Should().Contain(new[]
        {
            $"PROJECT:{PublishedProjectId}:MILESTONE_COMPLETED:{milestoneId}",
            $"PROJECT:{PublishedProjectId}:MEMBER_JOINED:member-backer",
        });
        history.Single(row => row.kind == "MEMBER_JOINED").actorId.Should().Be(Backer);
        card = await SubjectCardAsync(FeedSubjectKind.PROJECT, PublishedProjectId);
        card.activityCount.Should().Be(3);
        card.lastActivityAt.Should().BeAfter(card.createdAt.AddHours(6), "a month after the launch the cooldown is long over");
        (await RunCycleAsync()).ActivitiesWritten.Should().Be(0);
    }

    [PostgresFact]
    public async Task AnOpportunityAndAnEvent_KeepOneCardThroughTheirStates_AndACancelledEventIsRetracted()
    {
        var opportunityId = await OpenOpportunityAsync();
        var openedAt = Now();
        await SetOpportunityAsync(opportunityId, OpportunityStatus.OPEN, openedAt);
        var eventId = await ScheduleEventAsync("Barn raising", EventVisibility.PUBLIC);
        await SetEventAsync(eventId, EventStatus.SCHEDULED, openedAt);

        (await RunCycleAsync()).Projected.Should().Be(2);
        var opportunityCard = await SubjectCardAsync(FeedSubjectKind.OPPORTUNITY, opportunityId);
        var eventCard = await SubjectCardAsync(FeedSubjectKind.EVENT, eventId);
        opportunityCard.activityState.Should().Be("OPEN");
        eventCard.activityState.Should().Be("SCHEDULED");

        _clock.Advance(TimeSpan.FromHours(1));
        await SetOpportunityAsync(opportunityId, OpportunityStatus.FILLED, Now());
        await SetEventAsync(eventId, EventStatus.LIVE, Now());
        (await RunCycleAsync()).ActivitiesWritten.Should().Be(2);
        opportunityCard = await SubjectCardAsync(FeedSubjectKind.OPPORTUNITY, opportunityId);
        opportunityCard.activityState.Should().Be("FILLED");
        opportunityCard.lastActivityAt.Should().BeCloseTo(openedAt, TimeSpan.FromSeconds(1), "inside the cooldown");

        _clock.Advance(TimeSpan.FromHours(6));
        var closedAt = Now();
        await SetOpportunityAsync(opportunityId, OpportunityStatus.CLOSED, closedAt);
        await SetEventAsync(eventId, EventStatus.COMPLETED, closedAt);
        (await RunCycleAsync()).Retracted.Should().Be(0, "closing and ending update the state; the cards stay");
        opportunityCard = await SubjectCardAsync(FeedSubjectKind.OPPORTUNITY, opportunityId);
        opportunityCard.activityState.Should().Be("CLOSED");
        opportunityCard.retractedAt.Should().BeNull();
        opportunityCard.lastActivityAt.Should().BeCloseTo(closedAt, TimeSpan.FromSeconds(1));
        (await SubjectCardAsync(FeedSubjectKind.EVENT, eventId)).activityState.Should().Be("ENDED");

        await SetEventAsync(eventId, EventStatus.CANCELLED, Now());
        (await RunCycleAsync()).Retracted.Should().Be(1);
        (await SubjectCardAsync(FeedSubjectKind.EVENT, eventId)).retractedAt.Should().NotBeNull("retracted, not deleted");
        (await EnvelopesAsync()).Where(row => row.subjectId == opportunityId || row.subjectId == eventId).Should().HaveCount(2);
    }

    [PostgresFact]
    public async Task ANewMember_GetsExactlyOneJoinedCard_ForSignedInReadersOnly_AndADeactivatedOneIsRetracted()
    {
        await AddUserAsync("user-nia", "Nia Newcomer", verified: true, bio: "Beekeeper and carpenter.\nSecond line stays private.", image: "https://img.test/nia.png");
        await AddUserAsync("user-unverified", "Una Unverified", verified: false);
        await AddUserAsync("user-nameless", null, verified: true);

        (await RunCycleAsync()).Projected.Should().Be(1, "only a verified sign-up with a display name is a member to show");
        var card = await SubjectCardAsync(FeedSubjectKind.MEMBER, "user-nia");
        card.authorId.Should().Be("user-nia");
        card.type.Should().Be(PostType.MEMBER_JOINED);
        card.sourceType.Should().BeNull();
        card.snapshot.Should().Contain("Nia Newcomer").And.Contain("https://img.test/nia.png").And.Contain("Beekeeper and carpenter.")
            .And.NotContain("Second line").And.NotContain("example.test", "never the email");

        var again = await RunCycleAsync();
        again.Projected.Should().Be(0);
        again.AlreadyProjected.Should().Be(1);

        (await ReadAsAsync(card.id, Stranger)).IsSuccess.Should().BeTrue("every signed-in member may read it");
        (await ReadAsAsync(card.id, null)).Type.Should().Be(ResultType.NotFound, "a viewer with no identity may not");
        await using (var context = NewContext())
        {
            (await context.Posts.ReadableBy(null).AnyAsync(post => post.id == card.id)).Should().BeFalse();
            (await context.Posts.ReadableBy(Stranger).AnyAsync(post => post.id == card.id)).Should().BeTrue();
        }

        await SetUserAsync("user-nia", verified: false);
        (await RunCycleAsync()).Retracted.Should().Be(1);
        (await ReadAsAsync(card.id, Stranger)).Type.Should().Be(ResultType.NotFound);
        (await SubjectCardAsync(FeedSubjectKind.MEMBER, "user-nia")).retractedAt.Should().NotBeNull();

        await SetUserAsync("user-nia", verified: true);
        (await RunCycleAsync()).Restored.Should().Be(1);
        (await SubjectCardAsync(FeedSubjectKind.MEMBER, "user-nia")).id.Should().Be(card.id, "the same card comes back");
    }

    [PostgresFact]
    public async Task AMemberWhoJoinedLongAgo_GetsTheirCardOnBackfill_DatedAtTheirAccount()
    {
        var joinedAt = Now().AddMonths(-3);
        await AddUserAsync("user-veteran", "Val Veteran", verified: true, createdAt: joinedAt);

        (await RunCycleAsync()).Projected.Should().Be(0, "an account that old is outside the look-back window");
        await using (var context = NewContext())
            (await Cycle(context).BackfillAsync(dryRun: false)).Projected.Should().Be(2, "the published project's card and the veteran's");

        var card = await SubjectCardAsync(FeedSubjectKind.MEMBER, "user-veteran");
        card.createdAt.Should().BeCloseTo(joinedAt, TimeSpan.FromSeconds(1));
        card.lastActivityAt.Should().BeCloseTo(joinedAt, TimeSpan.FromSeconds(1), "history sorts by its own date and cannot flood the top");
    }

    [PostgresFact]
    public async Task AProposalOnADraftProject_IsCardedForItsTeamOnly_AndADraftProposalHasNoCard()
    {
        await AddProposalAsync("proposal-team", DraftProjectId, ProposalStatus.ACTIVE);
        await AddProposalAsync("proposal-public", PublishedProjectId, ProposalStatus.ACTIVE);
        await AddProposalAsync("proposal-draft", PublishedProjectId, ProposalStatus.DRAFT);

        (await RunCycleAsync()).Projected.Should().Be(2, "a DRAFT proposal is private to its author and managers, so it has no card");
        var teamCard = await SubjectCardAsync(FeedSubjectKind.PROPOSAL, "proposal-team");
        var publicCard = await SubjectCardAsync(FeedSubjectKind.PROPOSAL, "proposal-public");
        teamCard.type.Should().Be(PostType.PROPOSAL);
        teamCard.projectId.Should().Be(DraftProjectId, "the project is what keeps a draft project's talk with its team");

        (await ReadAsAsync(teamCard.id, Stranger)).Type.Should().Be(ResultType.NotFound);
        (await ReadAsAsync(teamCard.id, Teammate)).IsSuccess.Should().BeTrue();
        await using (var context = NewContext())
        {
            var strangerSees = await context.Posts.ReadableBy(Stranger).Select(post => post.id).ToListAsync();
            strangerSees.Should().Contain(publicCard.id).And.NotContain(teamCard.id);
            (await context.Posts.ReadableBy(null).Select(post => post.id).ToListAsync()).Should().Contain(publicCard.id);
        }

        await SetProposalAsync("proposal-public", ProposalStatus.PASSED);
        (await RunCycleAsync()).ActivitiesWritten.Should().Be(1);
        publicCard = await SubjectCardAsync(FeedSubjectKind.PROPOSAL, "proposal-public");
        publicCard.activityState.Should().Be("PASSED");
        publicCard.activityCount.Should().Be(2);
    }

    [PostgresFact]
    public async Task AProduct_GetsOneCard_ItsUnlistingUpdatesTheState_AndADraftProjectsProductStaysWithTheTeam()
    {
        await AddProductAsync("product-public", PublishedProjectId);
        await AddProductAsync("product-draft", DraftProjectId);

        (await RunCycleAsync()).Projected.Should().Be(2);
        var publicCard = await SubjectCardAsync(FeedSubjectKind.PRODUCT, "product-public");
        var draftCard = await SubjectCardAsync(FeedSubjectKind.PRODUCT, "product-draft");
        publicCard.type.Should().Be(PostType.SHOP_ITEM);
        publicCard.activityState.Should().Be("LISTED");
        (await ReadAsAsync(draftCard.id, Stranger)).Type.Should().Be(ResultType.NotFound);
        (await ReadAsAsync(draftCard.id, Teammate)).IsSuccess.Should().BeTrue();

        await using (var context = NewContext())
        {
            await context.Products.Where(row => row.id == "product-public").ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.isActive, false)
                .SetProperty(row => row.updatedAt, Now()));
        }

        (await RunCycleAsync()).ActivitiesWritten.Should().Be(1);
        publicCard = await SubjectCardAsync(FeedSubjectKind.PRODUCT, "product-public");
        publicCard.activityState.Should().Be("UNLISTED");
        publicCard.retractedAt.Should().BeNull("an unlisted product keeps its card, saying so");
    }

    [PostgresFact]
    public async Task EveryCardTheProjectorWrites_IsRecognisedAsTheSystems_AndAPersonsNoteIsNot()
    {
        await AddUserAsync("user-nia", "Nia Newcomer", verified: true);
        await AddProposalAsync("proposal-public", PublishedProjectId, ProposalStatus.ACTIVE);
        await AddProductAsync("product-public", PublishedProjectId);
        var taskId = await CreateTaskAsync("Hang the doors");
        await SetTaskTimesAsync(taskId, createdAt: Now(), updatedAt: Now());
        var noteId = await WriteFieldNoteAsync("A note a person wrote.");

        (await RunCycleAsync()).Projected.Should().Be(4);

        await using var context = NewContext();
        var cards = await context.Posts.AsNoTracking().Where(post => post.subjectKind != null && post.subjectKind != FeedSubjectKind.NOTE).ToListAsync();
        cards.Select(card => card.subjectKind!.Value).Should().BeEquivalentTo(
            new[] { FeedSubjectKind.MEMBER, FeedSubjectKind.PROPOSAL, FeedSubjectKind.PRODUCT, FeedSubjectKind.TASK });
        cards.Should().OnlyContain(card => FeedProjectionRules.IsProjectorWritten(card), "the edit/delete/own-post guards must treat these as system rows");
        cards.Where(card => card.sourceType == null).Should().HaveCount(3, "the three kinds with no source type are exactly why a sourceType check is not enough");
        FeedProjectionRules.IsProjectorWritten(await context.Posts.AsNoTracking().SingleAsync(post => post.id == noteId)).Should().BeFalse();
        (await context.Posts.Where(FeedProjectionRules.IsProjectorCard).CountAsync()).Should().Be(4);
    }

    [PostgresFact]
    public async Task ASystemCard_CannotBeEditedOrDeletedByThePersonNamedOnIt_AndIsNotTheirPost()
    {
        await AddUserAsync("user-nia", "Nia Newcomer", verified: true);
        await AddProposalAsync("proposal-public", PublishedProjectId, ProposalStatus.ACTIVE);
        await AddProductAsync("product-public", PublishedProjectId);
        var noteId = await WriteFieldNoteAsync("A note its author may edit.");
        (await RunCycleAsync()).Projected.Should().Be(3);

        var named = new[]
        {
            (Card: await SubjectCardAsync(FeedSubjectKind.MEMBER, "user-nia"), Person: "user-nia"),
            (Card: await SubjectCardAsync(FeedSubjectKind.PROPOSAL, "proposal-public"), Person: Founder),
            (Card: await SubjectCardAsync(FeedSubjectKind.PRODUCT, "product-public"), Person: Founder),
        };
        foreach (var (card, person) in named)
        {
            card.authorId.Should().Be(person, "the person is named on the card, which is exactly the risk");
            await using var context = NewContext();
            (await Posts(context).UpdateAsync(card.id, person, new UpdatePostDto
            {
                Title = "Rewritten", Content = "Rewritten by its named author", Visibility = PostVisibility.PRIVATE, IsPinned = true,
            })).Type.Should().Be(ResultType.Forbidden, $"{card.subjectKind}: PUT");
            (await Posts(context).DeleteAsync(card.id, person)).Type.Should().Be(ResultType.Forbidden, $"{card.subjectKind}: DELETE");

            var after = await SubjectCardAsync(card.subjectKind!.Value, card.subjectId!);
            (after.title, after.content, after.visibility, after.isPinned).Should().Be((card.title, card.content, card.visibility, card.isPinned));
        }

        await using (var context = NewContext())
        {
            Succeeded(await Posts(context).UpdateAsync(noteId, Founder, new UpdatePostDto { Content = "Edited by its author." }));
            var byAuthor = Succeeded(await Posts(context).GetByUserIdAsync(Founder));
            byAuthor.Select(post => post.Id).Should().Equal(noteId).And.NotContain(named.Select(item => item.Card.id));
            Succeeded(await Posts(context).GetByAuthorForViewerAsync(Founder, Stranger)).Select(post => post.Id)
                .Should().Equal(new[] { noteId }, "a project's field notes never list system cards");
            Succeeded(await Posts(context).GetByUserIdAsync("user-nia")).Should().BeEmpty();
        }
    }

    [PostgresFact]
    public async Task ARetractedPostIsNotInThePublicPostsByUser()
    {
        var noteId = await WriteFieldNoteAsync("Hidden after a retraction.");
        await using (var context = NewContext())
            await context.Posts.Where(post => post.id == noteId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.visibility, PostVisibility.PUBLIC));
        await using (var read = NewContext())
            Succeeded(await Posts(read).GetByUserIdAsync(Founder)).Should().ContainSingle("the listing is not vacuous: a public note shows");

        await using (var context = NewContext())
            await context.Posts.Where(post => post.id == noteId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.retractedAt, Now()));
        await using var after = NewContext();
        Succeeded(await Posts(after).GetByUserIdAsync(Founder)).Should().BeEmpty();
    }

    [PostgresFact]
    public async Task AHelpRequestTheCardCarries_StaysItsAuthors_AndWithdrawingItClearsTheCardsHelpState()
    {
        var taskId = await CreateTaskAsync("Frame the east wall");
        await SetTaskTimesAsync(taskId, createdAt: Now(), updatedAt: Now());
        var askId = await SeedAskAsync(taskId, PostVisibility.PUBLIC);

        (await RunCycleAsync(sweep: true)).HelpAbsorbed.Should().Be(1);
        var card = await SubjectCardAsync(FeedSubjectKind.TASK, taskId);
        card.snapshot.Should().Contain("\"helpWanted\": true");

        await using (var context = NewContext())
        {
            var dto = Succeeded(await Tasks(context).GetByIdAsync(taskId));
            dto.HelpWanted.Should().NotBeNull("the task DTO still carries the ask after the card absorbed it").And.Subject
                .Should().BeOfType<TaskHelpWantedDto>().Which.PostId.Should().Be(askId);

            Succeeded(await Posts(context).GetForViewerAsync(askId, Teammate)).Id.Should().Be(askId);
            (await ReadAsAsync(askId, Stranger)).Type.Should().Be(ResultType.NotFound, "it is still out of everyone else's feed reads");
            Succeeded(await Posts(context).UpdateAsync(askId, Teammate, new UpdatePostDto { Content = "Updated: Sunday instead." }));
            (await context.Posts.ReadableBy(Stranger).Where(post => post.taskId == taskId || post.subjectId == taskId).ToListAsync())
                .Should().ContainSingle("the feed serves one card for the task").Which.id.Should().Be(card.id);
        }

        await using (var context = NewContext())
            Succeeded(await Posts(context).DeleteAsync(askId, Teammate));

        (await RunCycleAsync(sweep: true)).HelpWithdrawn.Should().Be(1);
        card = await SubjectCardAsync(FeedSubjectKind.TASK, taskId);
        card.snapshot.Should().Contain("\"helpWanted\": false");
        (await ActivitiesOfAsync(card.id)).Select(row => row.sourceKey).Should().Contain(
            $"TASK:{taskId}:HELP_REQUESTED:{askId}", $"TASK:{taskId}:HELP_WITHDRAWN:{askId}");
        card.activityState.Should().Be("OPEN", "withdrawing an ask does not move the task");
        (await RunCycleAsync(sweep: true)).HelpWithdrawn.Should().Be(0);
    }

    [PostgresFact]
    public async Task ALateFoundOlderFundingMark_NeverOverwritesAHigherOne_OrMovesTheCardBackwards()
    {
        await TouchProjectAsync(PublishedProjectId);
        await RunCycleAsync();
        var project = new FeedSubjectRef(FeedSubjectKind.PROJECT, PublishedProjectId);
        var half = Now();
        var quarter = half.AddHours(-30);
        await using var context = NewContext();
        var store = new FeedEnvelopeStore(context);
        FeedActivityWrite Mark(int percent, DateTime at) => new(
            project, FeedActivityKinds.Funding, FeedStates.Funding(percent), true, false, Founder, at,
            FeedActivityKeys.Child(project, FeedStates.Funding(percent), null));

        (await store.ApplyActivityAsync(Mark(50, half), Now(), TimeSpan.FromHours(6))).Should().Be(FeedActivityOutcome.Applied);
        var before = await SubjectCardAsync(FeedSubjectKind.PROJECT, PublishedProjectId);
        (await store.ApplyActivityAsync(Mark(25, quarter), Now(), TimeSpan.FromHours(6))).Should().Be(FeedActivityOutcome.Applied);

        var after = await SubjectCardAsync(FeedSubjectKind.PROJECT, PublishedProjectId);
        after.activityState.Should().Be("FUNDING_50");
        after.snapshot.Should().Contain("FUNDING_50");
        after.activityCount.Should().Be(before.activityCount + 1, "the older mark is still history");
        after.lastActivityAt.Should().Be(before.lastActivityAt);
    }

    [PostgresFact]
    public async Task ASubjectSweep_ReChecksMemberCardsOutsideTheWindow_AndTheReaderSaysMissingFromUnreadable()
    {
        await AddUserAsync("user-nia", "Nia Newcomer", verified: true);
        await AddProposalAsync("proposal-gone", PublishedProjectId, ProposalStatus.ACTIVE);
        await AddProposalAsync("proposal-team", DraftProjectId, ProposalStatus.ACTIVE);
        (await RunCycleAsync()).Projected.Should().Be(3);

        // Thirty minutes later, with neither row touched, only the shorter subject sweep looks again.
        _clock.Advance(TimeSpan.FromMinutes(30));
        await using (var context = NewContext())
        {
            await context.Users.Where(row => row.id == "user-nia")
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.emailVerified, (DateTime?)null));
            await context.Proposals.Where(row => row.id == "proposal-gone").ExecuteDeleteAsync();
        }

        var plain = await RunCycleAsync();
        plain.Retracted.Should().Be(0);
        plain.Removed.Should().Be(0, "the 10-minute window no longer sees either row");

        FeedProjectorRun swept;
        await using (var context = NewContext())
            swept = await Cycle(context).RunAsync(sweep: false, new FeedProjectorWatermark(), CancellationToken.None, subjectSweep: true);
        swept.Retracted.Should().Be(1, "the member who lost eligibility");
        swept.Removed.Should().Be(1, "the proposal that was deleted");

        await using var read = NewContext();
        var reader = new FeedSourceReader(read);
        (await reader.ReadSubjectsByIdsAsync(FeedSubjectKind.PROPOSAL, ["proposal-gone"])).Should().BeEmpty("a missing subject is an absent row");
        (await reader.ReadSubjectsByIdsAsync(FeedSubjectKind.MEMBER, ["user-nia"])).Single().Should().BeOfType<MemberSource>()
            .Which.EmailVerified.Should().BeNull("an ineligible subject is a row the rules can judge");
        (await reader.ReadSubjectsByIdsAsync(FeedSubjectKind.PROPOSAL, ["proposal-team"])).Single().Should().BeOfType<ProposalSource>()
            .Which.ProjectStatus.Should().Be(ProjectStatus.DRAFT, "the parent project's state rides with the proposal");
    }

    [PostgresFact]
    public async Task AModeratedCard_StaysRetractedAcrossTheProjectorAndTheBackfill_UntilAnOperatorLiftsIt()
    {
        await TouchProjectAsync(PublishedProjectId);
        await RunCycleAsync();
        var card = await SubjectCardAsync(FeedSubjectKind.PROJECT, PublishedProjectId);

        // What the operator's retract does: retract the row and record MODERATED.
        var moderatedAt = Now();
        await using (var context = NewContext())
        {
            await context.Posts.Where(post => post.id == card.id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.retractedAt, moderatedAt));
            context.FeedActivities.Add(new FeedActivity
            {
                id = Guid.NewGuid().ToString(), postId = card.id, kind = FeedActivityKinds.Moderated, actorId = Founder,
                occurredAt = moderatedAt, sourceKey = $"MODERATED:{card.id}:1", createdAt = moderatedAt,
            });
            await context.SaveChangesAsync();
        }

        var cycle = await RunCycleAsync(sweep: true);
        cycle.Restored.Should().Be(0, "the project still earns a card, which is not a reason to undo a moderator");
        (await SubjectCardAsync(FeedSubjectKind.PROJECT, PublishedProjectId)).retractedAt.Should().NotBeNull();
        await using (var context = NewContext())
        {
            await Cycle(context).BackfillAsync(dryRun: false);
            context.ProjectMembers.Add(new ProjectMember
            {
                id = "member-late", projectId = PublishedProjectId, userId = Backer, role = ProjectRole.CONTRIBUTOR, joinedAt = Now(),
            });
            context.Posts.Add(new Post
            {
                id = "legacy-member-card", authorId = Backer, projectId = PublishedProjectId, type = PostType.MEMBER_JOINED,
                visibility = PostVisibility.PUBLIC, content = "Joined.", sourceType = FeedSourceType.PROJECT_MEMBER,
                sourceId = "member-late", createdAt = Now(), updatedAt = Now(),
            });
            await context.SaveChangesAsync();
        }

        var activitiesBefore = (await ActivitiesOfAsync(card.id)).Count;
        await using (var context = NewContext())
        {
            var backfill = new FeedSubjectBackfill(
                new ArdaNova.Infrastructure.Repositories.Repository<Post>(context), new FeedEnvelopeStore(context),
                new FeedProjectorOptions(), _clock);
            (await backfill.RunAsync(dryRun: false)).Conflicts.Should().BeGreaterThan(0, "nothing is folded into a moderated card");
        }

        (await ActivitiesOfAsync(card.id)).Should().HaveCount(activitiesBefore);
        (await SubjectCardAsync(FeedSubjectKind.PROJECT, PublishedProjectId)).retractedAt.Should().NotBeNull("backfill never restores either");

        _clock.Advance(TimeSpan.FromHours(1));
        await using (var context = NewContext())
        {
            context.FeedActivities.Add(new FeedActivity
            {
                id = Guid.NewGuid().ToString(), postId = card.id, kind = FeedActivityKinds.ModerationLifted, actorId = Founder,
                occurredAt = Now(), sourceKey = $"MODERATION_LIFTED:{card.id}:1", createdAt = Now(),
            });
            await context.SaveChangesAsync();
        }

        (await RunCycleAsync(sweep: true)).Restored.Should().Be(1);
        (await SubjectCardAsync(FeedSubjectKind.PROJECT, PublishedProjectId)).retractedAt.Should().BeNull();
    }

    [PostgresFact]
    public async Task AProjectBackInDraft_NarrowsItsCardsToTheTeamAndRetractsItsOwn_AndPublishingWidensThemAgain()
    {
        await TouchProjectAsync(PublishedProjectId);
        var taskId = await CreateTaskAsync("Hang the doors");
        await SetTaskTimesAsync(taskId, createdAt: Now(), updatedAt: Now());
        await AddProposalAsync("proposal-p", PublishedProjectId, ProposalStatus.ACTIVE);
        await AddProductAsync("product-p", PublishedProjectId);
        var opportunityId = await OpenOpportunityAsync();
        await SetOpportunityAsync(opportunityId, OpportunityStatus.OPEN, Now());
        var eventId = await ScheduleEventAsync("Barn raising", EventVisibility.PUBLIC);
        await SetEventAsync(eventId, EventStatus.SCHEDULED, Now());
        await RunCycleAsync();

        async Task<Dictionary<string, Post>> CardsAsync()
        {
            await using var context = NewContext();
            return (await context.Posts.AsNoTracking().Where(post => post.subjectKind != null && post.subjectKind != FeedSubjectKind.NOTE).ToListAsync())
                .ToDictionary(post => post.subjectId!);
        }

        var cards = await CardsAsync();
        cards.Values.Should().OnlyContain(post => post.visibility == PostVisibility.PUBLIC && post.retractedAt == null);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await using (var context = NewContext())
            await context.Projects.Where(row => row.id == PublishedProjectId).ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.status, ProjectStatus.DRAFT).SetProperty(row => row.updatedAt, Now()));
        var narrowed = await RunCycleAsync();
        narrowed.Retracted.Should().Be(1, "the project's own card");
        narrowed.Resynced.Should().Be(5, "task, proposal, product, opportunity and event");

        cards = await CardsAsync();
        cards[PublishedProjectId].retractedAt.Should().NotBeNull();
        foreach (var id in new[] { taskId, "proposal-p", "product-p", opportunityId, eventId })
        {
            cards[id].visibility.Should().Be(PostVisibility.PROJECT_MEMBERS, id);
            (await ReadAsAsync(cards[id].id, Stranger)).Type.Should().Be(ResultType.NotFound, id);
            (await ReadAsAsync(cards[id].id, Teammate)).IsSuccess.Should().BeTrue(id);
        }

        _clock.Advance(TimeSpan.FromMinutes(1));
        await using (var context = NewContext())
            await context.Projects.Where(row => row.id == PublishedProjectId).ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.status, ProjectStatus.PUBLISHED).SetProperty(row => row.updatedAt, Now()));
        var widened = await RunCycleAsync();
        widened.Restored.Should().Be(1);
        widened.Resynced.Should().Be(5);
        (await CardsAsync()).Values.Should().OnlyContain(post => post.visibility == PostVisibility.PUBLIC && post.retractedAt == null);
    }

    [PostgresFact]
    public async Task TwoWritersForOneObject_CreateOneCard_BecauseTheSubjectLockMakesTheSecondSeeTheFirst()
    {
        var subject = new FeedSubjectRef(FeedSubjectKind.PROJECT, "project-race");
        var now = Now();
        var projectCard = new FeedEnvelope(
            PostType.PROJECT_LAUNCHED, new FeedSourceKey(FeedSourceType.PROJECT, "project-race"), PostVisibility.PUBLIC,
            Founder, now, "Race", "Opened to the public.", null, new FeedEnvelopeTargets(), null,
            new FeedCardSubject(subject, "PUBLISHED", "{}", now, []));
        // What a person-published card for the same object looks like: no source key, same subject.
        var published = new FeedEnvelope(
            PostType.POST, null, PostVisibility.PUBLIC, Founder, now, "Race", "Shared", null, new FeedEnvelopeTargets(), null,
            new FeedCardSubject(subject, "PUBLISHED", "{}", now, []));

        await using var rival = NewContext();
        await using var rivalTransaction = await rival.Database.BeginTransactionAsync();
        await FeedEnvelopeStore.LockSubjectAsync(rival, subject, CancellationToken.None);

        await using var projector = NewContext();
        var projecting = new FeedEnvelopeStore(projector).InsertAsync(projectCard, now);
        await Task.Delay(TimeSpan.FromSeconds(1));
        projecting.IsCompleted.Should().BeFalse("the projector waits for whoever holds the object's lock");

        rival.Posts.Add(FeedProjectionRules.ToPost(published, now));
        await rival.SaveChangesAsync();
        await rivalTransaction.CommitAsync();

        (await projecting).Should().Be(FeedInsertOutcome.AlreadyProjected);
        await using var check = NewContext();
        (await check.Posts.CountAsync(post => post.subjectKind == FeedSubjectKind.PROJECT && post.subjectId == "project-race"))
            .Should().Be(1);
    }

    private DateTime Now() => _clock.GetUtcNow().UtcDateTime;

    private static long UnixSeconds(DateTime at)
        => new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private async Task<string> CreateTaskAsync(string title)
    {
        await using var context = NewContext();
        return Succeeded(await Tasks(context).CreateAsync(new CreateTaskDto { ProjectId = PublishedProjectId, Title = title })).Id;
    }

    private async Task SetTaskTimesAsync(string taskId, DateTime? createdAt = null, DateTime? updatedAt = null, DateTime? completedAt = null)
    {
        await using var context = NewContext();
        var task = await context.ProjectTasks.SingleAsync(row => row.id == taskId);
        task.createdAt = createdAt ?? task.createdAt;
        task.updatedAt = updatedAt ?? task.updatedAt;
        task.completedAt = completedAt ?? task.completedAt;
        await context.SaveChangesAsync();
    }

    /// <summary>The one live card a person's help request becomes (Post.taskId is unique): a row as PostService writes it.</summary>
    private async Task<string> SeedAskAsync(string taskId, PostVisibility visibility)
    {
        await using var context = NewContext();
        var id = Guid.NewGuid().ToString();
        context.Posts.Add(new Post
        {
            id = id,
            authorId = Teammate,
            projectId = PublishedProjectId,
            taskId = taskId,
            type = PostType.HELP_WANTED,
            visibility = visibility,
            content = "Need two hands on Saturday.",
            createdAt = Now(),
            updatedAt = Now(),
        });
        await context.SaveChangesAsync();
        return id;
    }

    private async Task TouchProjectAsync(string projectId)
    {
        await using var context = NewContext();
        await context.Projects.Where(row => row.id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.updatedAt, Now()));
    }

    private async Task<Post> SubjectCardAsync(FeedSubjectKind kind, string subjectId)
    {
        await using var context = NewContext();
        return await context.Posts.AsNoTracking().SingleAsync(post => post.subjectKind == kind && post.subjectId == subjectId);
    }

    private async Task<List<FeedActivity>> ActivitiesOfAsync(string postId)
    {
        await using var context = NewContext();
        return await context.FeedActivities.AsNoTracking().Where(row => row.postId == postId)
            .OrderBy(row => row.occurredAt).ThenBy(row => row.sourceKey).ToListAsync();
    }

    private async Task<string> OpenOpportunityAsync()
    {
        await using var context = NewContext();
        return Succeeded(await Opportunities(context).CreateAsync(new CreateOpportunityDto
        {
            PosterId = Founder,
            Title = "Site carpenter",
            Description = "Frame the south wall.",
            Type = OpportunityType.PROJECT_ROLE,
            ExperienceLevel = ExperienceLevel.MID,
            ProjectId = PublishedProjectId,
            IsOpenForApplications = false,
        })).Id;
    }

    private async Task SetOpportunityAsync(string id, OpportunityStatus status, DateTime at)
    {
        await using var context = NewContext();
        await context.Opportunities.Where(row => row.id == id).ExecuteUpdateAsync(setters => setters
            .SetProperty(row => row.status, status)
            .SetProperty(row => row.updatedAt, at));
    }

    private async Task SetEventAsync(string id, EventStatus status, DateTime at)
    {
        await using var context = NewContext();
        await context.Events.Where(row => row.id == id).ExecuteUpdateAsync(setters => setters
            .SetProperty(row => row.status, status)
            .SetProperty(row => row.updatedAt, at));
    }

    private async Task AddUserAsync(
        string id, string? name, bool verified, string? bio = null, string? image = null, DateTime? createdAt = null)
    {
        await using var context = NewContext();
        var at = createdAt ?? Now();
        context.Users.Add(new User
        {
            id = id,
            email = $"{id}@example.test",
            name = name,
            bio = bio,
            image = image,
            emailVerified = verified ? at : null,
            createdAt = at,
            updatedAt = at,
        });
        await context.SaveChangesAsync();
    }

    private async Task SetUserAsync(string id, bool verified)
    {
        await using var context = NewContext();
        await context.Users.Where(row => row.id == id).ExecuteUpdateAsync(setters => setters
            .SetProperty(row => row.emailVerified, verified ? Now() : (DateTime?)null)
            .SetProperty(row => row.updatedAt, Now()));
    }

    private async Task AddProposalAsync(string id, string projectId, ProposalStatus status)
    {
        await using var context = NewContext();
        context.Proposals.Add(new Proposal
        {
            id = id,
            projectId = projectId,
            creatorId = Founder,
            type = ProposalType.GOVERNANCE,
            title = $"Proposal {id}",
            description = "Should the barn have a second door?",
            options = "[]",
            quorum = 10,
            threshold = 50,
            status = status,
            createdAt = Now(),
            updatedAt = Now(),
        });
        await context.SaveChangesAsync();
    }

    private async Task SetProposalAsync(string id, ProposalStatus status)
    {
        await using var context = NewContext();
        await context.Proposals.Where(row => row.id == id).ExecuteUpdateAsync(setters => setters
            .SetProperty(row => row.status, status)
            .SetProperty(row => row.updatedAt, Now()));
    }

    private async Task AddProductAsync(string id, string projectId)
    {
        await using var context = NewContext();
        context.Products.Add(new Product
        {
            id = id,
            projectId = projectId,
            userId = Founder,
            name = $"Barn board {id}",
            price = 12.5m,
            isActive = true,
            createdAt = Now(),
            updatedAt = Now(),
        });
        await context.SaveChangesAsync();
    }
}
