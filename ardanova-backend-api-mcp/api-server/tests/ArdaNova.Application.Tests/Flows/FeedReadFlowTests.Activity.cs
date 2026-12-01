namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Feed;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Feed;
using ArdaNova.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using TaskStatus = ArdaNova.Domain.Models.Enums.TaskStatus;

/// <summary>
/// Feed S4 (ranker, paging, read contract) on the shared throwaway database: activity-aware ranking, the
/// (lastActivityAt, id) keyset, new-since, state/activity on the card, views and kinds. Cards are written straight to
/// Post and FeedActivity because the projector lane that writes them lands separately; the read side is under test.
/// See Application/Feed/AGENTS.md §S4.
/// </summary>
public sealed partial class FeedReadFlowTests
{
    [PostgresFact]
    public async Task RowsWithNullActivityColumns_RankAndPageExactlyAsBefore_NewestFirst_AsNotesWithNoStateOrActivity()
    {
        var now = DateTime.UtcNow;
        var ids = new List<string>();
        for (var hours = 1; hours <= 6; hours++)
            ids.Add(await SeedCardAsync($"legacy-{hours}", $"user-legacy-{hours}", $"project-legacy-{hours}", now.AddHours(-hours)));

        var walked = new List<FeedCardDto>();
        string? cursor = null;
        do
        {
            var page = Succeeded(await Feed().GetPageAsync(new FeedPageRequest(Sol, Cursor: cursor, Limit: 2)));
            walked.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        walked.Select(card => card.Id).Should().Equal(ids, "a row the projector has not touched decays from createdAt, as before");
        walked.Should().OnlyContain(card =>
            card.Subject!.Kind == "NOTE" && card.Subject.Id == card.Id
            && card.State == null && card.Activity!.Count == 0 && card.Activity.Latest.Count == 0
            && card.Priority == FeedPriority.Normal
            && card.Reasons.All(reason => reason.Kind != nameof(FeedReasonKind.StateChanged)));
    }

    [PostgresFact]
    public async Task ABumpedCard_AlreadyServed_LandsAboveAsOf_AndIsNeverServedTwiceInOneScroll()
    {
        var ids = await SeedSixAgedCardsAsync();
        var pinned = DateTime.UtcNow;
        var first = Succeeded(await Feed().GetPageAsync(new FeedPageRequest(Sol, Limit: 3)));
        first.Items.Select(card => card.Id).Should().Equal(ids.Take(3));

        await Task.Delay(30);
        await BumpAsync(ids[1], DateTime.UtcNow);
        var rest = await ContinueAsync(Sol, first.NextCursor);
        rest.Should().Equal(ids.Skip(3), "the bump moved the served card above asOf, so this scroll never meets it again");
        rest.Should().NotIntersectWith(first.Items.Select(card => card.Id));

        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, pinned))).Count.Should().Be(1);
        (await PageAsync(Sol)).Items[0].Id.Should().Be(ids[1], "a fresh scroll shows the bumped card first");
    }

    [PostgresFact]
    public async Task ABumpedCard_NotYetServed_IsSkippedForThatScroll_CountedByNewSince_AndFirstOnTheNextScroll()
    {
        var ids = await SeedSixAgedCardsAsync();
        var pinned = DateTime.UtcNow;
        var first = Succeeded(await Feed().GetPageAsync(new FeedPageRequest(Sol, Limit: 3)));

        await Task.Delay(30);
        await BumpAsync(ids[5], DateTime.UtcNow);

        (await ContinueAsync(Sol, first.NextCursor)).Should().Equal(ids.Skip(3).Take(2), "an accepted skip: the pill, not this scroll, shows it");
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, pinned))).Should().Be(new FeedNewSinceDto(1, false));
        (await PageAsync(Sol)).Items[0].Id.Should().Be(ids[5]);
    }

    [PostgresFact]
    public async Task ABumpOnAPrivateObject_StaysInvisibleToAStranger_AndIsNotCountedForThem_ButIsForTheTeam()
    {
        var since = DateTime.UtcNow.AddMinutes(-5);
        var secret = await SeedCardAsync("secret-card", Fern, DraftId, DateTime.UtcNow.AddHours(-2));
        await SeedCardAsync("public-card", "user-quiet", "project-quiet", DateTime.UtcNow.AddHours(-3));
        await BumpAsync(secret, DateTime.UtcNow);

        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since))).Count
            .Should().Be(0, "the draft's bump is not news to someone who cannot open the draft");
        (await WalkAsync(Sol)).Should().NotContain(secret);
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(null, since))).Count.Should().Be(0);

        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Tam, since))).Count.Should().Be(1);
        (await PageAsync(Tam)).Items[0].Id.Should().Be(secret);

        (await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since, Scope: $"project:{DraftId}"))).Type
            .Should().Be(ResultType.NotFound, "a scoped count answers a draft exactly as the feed does");
    }

    [PostgresFact]
    public async Task NewSince_IsCappedAtNinetyNine_WithoutCountingTheRest()
    {
        var since = DateTime.UtcNow.AddHours(-1);
        await SeedNotesAsync(Enumerable.Range(0, 105)
            .Select(index => ($"project-burst-{index % 5}", $"user-burst-{index}", DateTime.UtcNow.AddMinutes(-10)))
            .ToList());

        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since))).Should().Be(new FeedNewSinceDto(99, true));
    }

    [PostgresFact]
    public async Task TheStateBoost_RaisesACardAboveAnOtherwiseEqualOne_AndStopsCountingAtThreeTransitions()
    {
        var at = WholeMilliseconds(DateTime.UtcNow).AddHours(-3);
        // Ties fall to id descending, so "boost-b" would lead "boost-a" and "boost-z" would lead "boost-y" on id alone.
        foreach (var (id, transitions) in new[] { ("boost-a", 1), ("boost-b", 0), ("boost-y", 6), ("boost-z", 3) })
        {
            var card = await SeedCardAsync(id, $"user-{id}", $"project-{id}", at, FeedSubjectKind.PROJECT, $"project-{id}", at, "FUNDED");
            for (var index = 0; index < transitions; index++)
                await AddActivityAsync(card, "FUNDING", $"MARK_{index}", Bo, DateTime.UtcNow.AddHours(-2).AddMinutes(index));
        }

        var page = await PageAsync(Sol);

        page.Items.Select(card => card.Id).Should().Equal("boost-z", "boost-y", "boost-a", "boost-b");
        page.Items.Where(card => card.Priority == FeedPriority.Raised).Select(card => card.Id)
            .Should().BeEquivalentTo("boost-z", "boost-y", "boost-a");
        page.Items[0].Reasons[0].Should().Match<FeedReasonDto>(reason => reason.Kind == nameof(FeedReasonKind.StateChanged) && reason.Text == "Now funded");
    }

    [PostgresFact]
    public async Task ATransitionOlderThanTheBoostWindow_NeitherRaisesNorBoostsACard()
    {
        var at = WholeMilliseconds(DateTime.UtcNow).AddHours(-3);
        var stale = await SeedCardAsync("stale-a", "user-stale-a", "project-stale-a", at, FeedSubjectKind.PROJECT, "project-stale-a", at, "FUNDED");
        await SeedCardAsync("stale-b", "user-stale-b", "project-stale-b", at);
        await AddActivityAsync(stale, "FUNDING", "MARK_1", Bo, DateTime.UtcNow.AddDays(-9));

        var page = await PageAsync(Sol);

        page.Items.Select(card => card.Id).Should().Equal("stale-b", "stale-a");
        page.Items.Should().OnlyContain(card => card.Priority == FeedPriority.Normal);
    }

    [PostgresFact]
    public async Task ViewsAndKinds_ReturnOnlyWhatTheyShould_AndNeverAnythingTheGateHides()
    {
        var recent = DateTime.UtcNow.AddHours(-4);
        await EnsureProjectAsync("p-own", Ada);
        await EnsureProjectAsync("p-mem", Sol, members: [Ada]);
        await EnsureProjectAsync("p-fol", Sol);
        await EnsureProjectAsync("p-str", Sol);
        await FollowProjectAsync(Ada, "p-fol");
        await FollowPersonAsync(Ada, Bo);
        var openTask = await SeedTaskAsync("p-str", "Hang the door", assignedToId: Ada, status: TaskStatus.IN_PROGRESS);
        var doneTask = await SeedTaskAsync("p-str", "Sand the door", assignedToId: Ada, status: TaskStatus.COMPLETED);
        var hiddenTask = await SeedTaskAsync(DraftId, "Test the prototype", assignedToId: Ada, status: TaskStatus.IN_PROGRESS);

        var own = await SeedRaisedAsync("v-own", Sol, "p-own", recent);
        var member = await SeedRaisedAsync("v-member", Sol, "p-mem", recent);
        var follow = await SeedRaisedAsync("v-follow", Sol, "p-fol", recent);
        var stranger = await SeedRaisedAsync("v-stranger", Sol, "p-str", recent);
        var taskOpen = await SeedCardAsync("v-task-open", Sol, "p-str", recent, FeedSubjectKind.TASK, openTask);
        var taskDone = await SeedCardAsync("v-task-done", Sol, "p-str", recent, FeedSubjectKind.TASK, doneTask);
        var authored = await SeedCardAsync("v-authored", Ada, "p-str", recent);
        var person = await SeedCardAsync("v-person", Bo, "p-str", recent);
        var hidden = await SeedCardAsync("v-hidden", Fern, DraftId, recent, FeedSubjectKind.TASK, hiddenTask);
        await AddActivityAsync(hidden, "TASK", "CLAIMED", Fern, DateTime.UtcNow.AddHours(-1));

        (await ViewAsync(Ada, "needs-you")).Should().BeEquivalentTo(
            new[] { own, member, taskOpen }, "raised on what she owns or belongs to, plus her unfinished task - not the followed or stranger's, not her finished task");
        (await ViewAsync(Ada, "following")).Should().BeEquivalentTo(new[] { own, member, follow, person });
        (await ViewAsync(Ada, "mine")).Should().BeEquivalentTo(new[] { own, taskOpen, taskDone, authored });
        (await ViewAsync(Ada, kinds: "TASK")).Should().BeEquivalentTo(new[] { taskOpen, taskDone });
        (await ViewAsync(Ada, kinds: "task,HOLOGRAM")).Should().BeEquivalentTo(new[] { taskOpen, taskDone }, "an unknown kind is ignored, not an error");
        (await ViewAsync(Ada, "needs-you", "TASK")).Should().BeEquivalentTo(new[] { taskOpen });
        (await ViewAsync(Ada, kinds: "NOTE")).Should().Contain(new[] { authored, person }).And.NotContain(new[] { own, taskOpen });
        (await ViewAsync(Ada, kinds: "HOLOGRAM")).Should().Contain(new[] { stranger, own }, "only unknown kinds filter nothing");

        foreach (var view in new[] { "all", "needs-you", "following", "mine" })
            (await ViewAsync(Ada, view)).Should().NotContain(hidden, $"Ada is not on the draft's team, so no view may show it ({view})");
        (await ViewAsync(Tam, "needs-you")).Should().Equal(new[] { hidden }, "the draft's own team does see its raised card");

        (await ViewAsync(null, "mine")).Should().BeEmpty("a signed-out reader has no personal view");

        var firstMine = Succeeded(await Feed().GetPageAsync(new FeedPageRequest(Ada, Limit: 1, View: "mine")));
        firstMine.NextCursor.Should().NotBeNull();
        (await Feed().GetPageAsync(new FeedPageRequest(Ada, Cursor: firstMine.NextCursor, View: "following"))).Type
            .Should().Be(ResultType.ValidationError, "changing the view starts a new cursor");
        (await Feed().GetPageAsync(new FeedPageRequest(Ada, Cursor: firstMine.NextCursor, View: "mine", Kinds: "TASK"))).Type
            .Should().Be(ResultType.ValidationError, "so does changing the kinds");
        Succeeded(await Feed().GetPageAsync(new FeedPageRequest(Ada, Cursor: firstMine.NextCursor, Limit: 1, View: "mine"))).Items
            .Should().ContainSingle();

        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Ada, DateTime.UtcNow.AddHours(-2), View: "mine"))).Count
            .Should().Be(0, "nothing mine moved in the last two hours");
    }

    [PostgresFact]
    public async Task StateAndActivity_NameAnActorOnlyToSomeoneWhoMaySeeThem_AndOnlyOnAnObjectTheViewerMayRead()
    {
        var at = WholeMilliseconds(DateTime.UtcNow).AddHours(-1);
        var funded = await SeedCardAsync(
            "card-funded", Fern, BarnId, at.AddHours(-5), FeedSubjectKind.PROJECT, BarnId, at, "FUNDED", activityCount: 5);
        await AddActivityAsync(funded, "FUNDING", "FUNDED", Bo, at);
        await AddActivityAsync(funded, "SHARED", null, Bo, at.AddMinutes(-10));
        await AddActivityAsync(funded, "MEMBER_JOINED", null, Ada, at.AddMinutes(-20));
        await AddActivityAsync(funded, "FUNDING", "MARK_50", Bo, at.AddMinutes(-30));

        var signedIn = (await PageAsync(Ada)).Items.Single(card => card.Id == funded);
        signedIn.State.Should().Be(new FeedStateDto("FUNDED", "Funded", at, "bo"));
        signedIn.Activity!.Count.Should().Be(5);
        signedIn.Activity.Latest.Select(item => (item.Kind, item.ActorName)).Should().Equal(
            ("FUNDING", "bo"), ("SHARED", "bo"), ("MEMBER_JOINED", "ada"));
        signedIn.Priority.Should().Be(FeedPriority.Raised);

        var signedOut = (await PageAsync(null!)).Items.Single(card => card.Id == funded);
        signedOut.State!.Code.Should().Be("FUNDED", "the project is public, so its state is");
        signedOut.State.ActorName.Should().BeNull("a signed-out reader may not see member profiles");
        signedOut.Activity!.Latest.Should().OnlyContain(item => item.ActorName == null);

        // A card that passes the post gate (no project, PUBLIC) but whose object is a private task: it is not a candidate at all.
        var draftTask = await SeedTaskAsync(DraftId, "Test the prototype", status: TaskStatus.REVIEW);
        var legacy = await SeedCardAsync("card-private-task", Fern, null, at, FeedSubjectKind.TASK, draftTask, at, "IN_REVIEW", activityCount: 2);
        await AddActivityAsync(legacy, "TASK", "IN_REVIEW", Fern, at);

        (await WalkAsync(Sol)).Should().NotContain(legacy, "the object's own page is closed to Sol");

        var team = (await PageAsync(Tam)).Items.Single(card => card.Id == legacy);
        team.State!.Code.Should().Be("IN_REVIEW");
        team.Activity!.Count.Should().Be(2);
        team.Priority.Should().Be(FeedPriority.Raised);
    }

    [PostgresFact]
    public async Task AnObjectThatGoesPrivateAfterAStateChange_IsNeitherServedNorCounted_BeforeTheProjectorRetractsItsCard()
    {
        var at = WholeMilliseconds(DateTime.UtcNow).AddMinutes(-30);
        var since = at.AddHours(-1);
        await EnsureProjectAsync("p-turns-private", Fern);
        var card = await SeedCardAsync("card-turns-private", Fern, null, at.AddHours(-2), FeedSubjectKind.PROJECT, "p-turns-private", at, "FUNDED");
        await AddActivityAsync(card, "FUNDING", "FUNDED", Fern, at);

        (await WalkAsync(Sol)).Should().Contain(card);
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since))).Count.Should().Be(1);

        await using (var context = NewContext())
            await context.Database.ExecuteSqlRawAsync("UPDATE \"Project\" SET status = 'DRAFT'::\"ProjectStatus\", \"publishedAt\" = NULL WHERE id = 'p-turns-private'");

        (await WalkAsync(Sol)).Should().NotContain(card, "the card has not been retracted yet, but its object is closed to Sol");
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since))).Count
            .Should().Be(0, "a state change on an object Sol cannot open is not news to Sol");
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Fern, since))).Count.Should().Be(1);
    }

    [PostgresFact]
    public async Task ACardWhoseSourceCannotBeRead_IsNotServedEvenWithASnapshot_AndOneWhoseObjectWentPrivateIsNot_Either()
    {
        string barnUpdate;
        await using (var context = NewContext())
            Succeeded(await Updates(context).CreateAsync(new CreateProjectUpdateDto { ProjectId = BarnId, UserId = Bo, Title = "Wall framed", Content = "South wall is up." }));

        await RunCycleAsync();
        await using (var context = NewContext())
        {
            barnUpdate = await context.Posts.Where(post => post.projectId == BarnId && post.sourceType == FeedSourceType.PROJECT_UPDATE).Select(post => post.id).SingleAsync();
            const string snapshot = """{"title":"Wall framed (stored)","body":"Stored copy of the update."}""";
            await context.Database.ExecuteSqlRawAsync("UPDATE \"Post\" SET \"snapshot\" = {0}::jsonb WHERE id = {1}", snapshot, barnUpdate);
        }

        Succeeded(await Feed().GetPageAsync(new FeedPageRequest(Ada, Limit: 50))).Items.Select(card => card.Id)
            .Should().Contain(barnUpdate, "the control: with the source readable the card is served");
        Succeeded(await FeedWithUnreadableSources().GetPageAsync(new FeedPageRequest(Ada, Limit: 50))).Items.Select(card => card.Id)
            .Should().NotContain(barnUpdate, "a snapshot never stands in for the re-read");

        await using (var context = NewContext())
            await context.Database.ExecuteSqlRawAsync("UPDATE \"Project\" SET status = 'DRAFT'::\"ProjectStatus\", \"publishedAt\" = NULL WHERE id = {0}", BarnId);
        Succeeded(await Feed().GetPageAsync(new FeedPageRequest(Ada, Limit: 50))).Items.Select(card => card.Id)
            .Should().NotContain(barnUpdate, "the object went private after the snapshot was written");
    }

    [PostgresFact]
    public async Task ACardWhoseSourceIsGone_IsNeitherServedNorCountedByNewSince_BeforeTheSweepRemovesIt()
    {
        var since = DateTime.UtcNow.AddMinutes(-5);
        await using (var context = NewContext())
            Succeeded(await Updates(context).CreateAsync(new CreateProjectUpdateDto { ProjectId = BarnId, UserId = Bo, Title = "Wall framed", Content = "South wall is up." }));
        await RunCycleAsync();
        string envelope;
        await using (var context = NewContext())
        {
            envelope = await context.Posts.Where(post => post.sourceType == FeedSourceType.PROJECT_UPDATE).Select(post => post.id).SingleAsync();
            await context.Database.ExecuteSqlRawAsync("UPDATE \"Post\" SET \"lastActivityAt\" = {0} WHERE id = {1}", DateTime.UtcNow, envelope);
        }

        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since))).Count.Should().Be(1, "the control: a live card counts");

        await using (var context = NewContext())
            await context.Database.ExecuteSqlRawAsync("DELETE FROM \"ProjectUpdate\"");

        (await WalkAsync(Sol)).Should().NotContain(envelope);
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since))).Count
            .Should().Be(0, "the pill counts only what a page would serve");
    }

    [PostgresFact]
    public async Task AMemberCard_IsHiddenFromTheSignedOut_ShowsOnlyNameAvatarAndHeadline_AndGoesWhenTheAccountStopsEarningIt()
    {
        var joined = DateTime.UtcNow.AddHours(-1);
        await using (var context = NewContext())
        {
            context.Users.Add(new User
            {
                id = "user-newbie", email = "newbie.private@example.test", name = "newbie", image = "https://img.example.test/n.png",
                bio = "Welder and tinkerer.\nCall me on 555-0100 after six.", phone = "555-0100", emailVerified = joined,
                createdAt = joined, updatedAt = joined,
            });
            await context.SaveChangesAsync();
        }

        var card = await SeedCardAsync("member-card", "user-newbie", null, joined, FeedSubjectKind.MEMBER, "user-newbie", type: PostType.MEMBER_JOINED);
        var since = joined.AddHours(-1);

        var seen = (await PageAsync(Sol)).Items.Single(item => item.Id == card);
        seen.Title.Should().Be("newbie");
        seen.Body.Should().Be("Welder and tinkerer.", "the first line of the bio is the headline, the rest is private");
        seen.Author.Should().Be(new FeedPersonDto("user-newbie", "newbie", "https://img.example.test/n.png"));
        System.Text.Json.JsonSerializer.Serialize(seen).Should().NotContain("555").And.NotContain("private@");

        (await PageAsync(null!)).Items.Select(item => item.Id).Should().NotContain(card, "a signed-out reader never sees a member card");
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(null, since))).Count.Should().Be(0);
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since))).Count.Should().Be(1);
        (await ViewAsync(null, kinds: "MEMBER")).Should().BeEmpty();

        await using (var context = NewContext())
            await context.Database.ExecuteSqlRawAsync("UPDATE \"User\" SET \"emailVerified\" = NULL WHERE id = 'user-newbie'");
        (await WalkAsync(Sol)).Should().NotContain(card, "an account that no longer earns the card is not served, retracted or not");
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since))).Count.Should().Be(0);
    }

    [PostgresFact]
    public async Task AProposalOrProductCard_OfAnUnpublishedProject_NeverReachesAStranger_ButDoesOfAPublishedOne()
    {
        var at = DateTime.UtcNow.AddHours(-2);
        var since = at.AddHours(-1);
        var served = new List<string>();
        var hidden = new List<string>();
        foreach (var (projectId, bucket) in new[] { (BarnId, served), (DraftId, hidden) })
        {
            await using (var context = NewContext())
            {
                context.Products.Add(new Product { id = $"product-{projectId}", projectId = projectId, userId = Fern, name = "Oak table", price = 120m, isActive = true, createdAt = at, updatedAt = at });
                context.Proposals.Add(new Proposal
                {
                    id = $"proposal-{projectId}", projectId = projectId, creatorId = Fern, type = ProposalType.GOVERNANCE, title = "Adopt a roof plan",
                    description = "Details.", options = "[]", quorum = 1, threshold = 51, status = ProposalStatus.ACTIVE, createdAt = at, updatedAt = at,
                });
                await context.SaveChangesAsync();
            }

            bucket.Add(await SeedCardAsync($"card-product-{projectId}", Fern, projectId, at, FeedSubjectKind.PRODUCT, $"product-{projectId}", type: PostType.SHOP_ITEM));
            bucket.Add(await SeedCardAsync($"card-proposal-{projectId}", Fern, projectId, at, FeedSubjectKind.PROPOSAL, $"proposal-{projectId}", type: PostType.PROPOSAL));
        }

        (await WalkAsync(Sol)).Should().Contain(served, "the control: the published project's cards are served").And.NotContain(hidden);
        (await WalkAsync(Ada)).Should().NotContain(hidden);
        (await PageAsync(null!)).Items.Select(item => item.Id).Should().Contain(served).And.NotContain(hidden);
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, since))).Count.Should().Be(served.Count);
        (await WalkAsync(Tam)).Should().Contain(hidden, "the draft's own team reads them");
    }

    [PostgresFact]
    public async Task ATaskCard_AsksForHelpThroughItsActivity_NotItsPostType_AndOnlyAnotherTeammateMayPickItUp()
    {
        var at = DateTime.UtcNow.AddHours(-2);
        var task = await SeedTaskAsync(BarnId, "Frame the east wall");
        var plain = await SeedTaskAsync(BarnId, "Order the nails");
        var asking = await SeedCardAsync("card-task-asking", Fern, BarnId, at, FeedSubjectKind.TASK, task, at, "OPEN", type: PostType.TASK_COMPLETED);
        await AddActivityAsync(asking, "HELP_REQUESTED", null, Fern, at);
        await SeedCardAsync("card-task-plain", Fern, BarnId, at.AddMinutes(-5), FeedSubjectKind.TASK, plain, at.AddMinutes(-5), "OPEN", type: PostType.TASK_COMPLETED);

        var teammate = (await PageAsync(Bo)).Items.Single(item => item.Id == asking);
        teammate.Task.Should().Be(new FeedTaskDto(task, "OPEN", AssigneeName: null, Paid: false));
        teammate.Viewer.CanClaim.Should().BeTrue();
        (await PageAsync(Bo)).Items.Single(item => item.Id == "card-task-plain").Task.Should().BeNull("no request, no ask");

        (await PageAsync(Fern)).Items.Single(item => item.Id == asking).Viewer.CanClaim.Should().BeFalse("the asker is not offered their own ask");
        var outsider = (await PageAsync(Ada)).Items.Single(item => item.Id == asking);
        outsider.Task!.State.Should().Be("OPEN");
        outsider.Viewer.CanClaim.Should().BeFalse("Ada is not on the barn's team");
    }

    /// <summary>lastActivityAt is timestamp(3) and rounds; a createdAt it must tie with has to be a whole millisecond too.</summary>
    private static DateTime WholeMilliseconds(DateTime value)
        => new(value.Ticks - value.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);

    private FeedService FeedWithUnreadableSources()
    {
        var context = new ArdaNovaDbContext(_options!);
        return new FeedService(
            new Repository<Post>(context),
            new Repository<Project>(context),
            new Repository<Guild>(context),
            new UnreadableSources(),
            new FeedReadStore(context),
            _clock);
    }

    /// <summary>A source reader whose reads all fail: hydration is degraded for every envelope.</summary>
    private sealed class UnreadableSources : IFeedSourceReader
    {
        public Task<IReadOnlyList<FeedSource>> ReadChangedSinceAsync(FeedSourceType kind, DateTime? since, CancellationToken ct = default)
            => throw new InvalidOperationException("sources are down");

        public Task<IReadOnlyList<FeedSource>> ReadByIdsAsync(FeedSourceType kind, IReadOnlyCollection<string> rowIds, CancellationToken ct = default)
            => throw new InvalidOperationException("sources are down");

        public Task<IReadOnlyList<FeedSubjectSource>> ReadSubjectsChangedSinceAsync(FeedSubjectKind kind, DateTime? since, CancellationToken ct = default)
            => throw new InvalidOperationException("sources are down");

        public Task<IReadOnlyList<FeedSubjectSource>> ReadSubjectsByIdsAsync(FeedSubjectKind kind, IReadOnlyCollection<string> ids, CancellationToken ct = default)
            => throw new InvalidOperationException("sources are down");
    }

    /// <summary>Six cards on six projects by six authors, 1 to 6 hours old, newest first: ranking is plain recency.</summary>
    private async Task<List<string>> SeedSixAgedCardsAsync()
    {
        var ids = new List<string>();
        for (var hours = 1; hours <= 6; hours++)
            ids.Add(await SeedCardAsync($"aged-{hours}", $"user-aged-{hours}", $"project-aged-{hours}", DateTime.UtcNow.AddHours(-hours)));
        return ids;
    }

    private async Task<List<string>> ContinueAsync(string? viewerId, string? cursor)
    {
        var ids = new List<string>();
        for (var pages = 0; pages < 30 && cursor is not null; pages++)
        {
            var page = Succeeded(await Feed().GetPageAsync(new FeedPageRequest(viewerId, Cursor: cursor, Limit: 3)));
            ids.AddRange(page.Items.Select(card => card.Id));
            cursor = page.NextCursor;
        }

        return ids;
    }

    private async Task<List<string>> ViewAsync(string? viewerId, string? view = null, string? kinds = null)
    {
        var ids = new List<string>();
        string? cursor = null;
        for (var pages = 0; pages < 30; pages++)
        {
            var page = Succeeded(await Feed().GetPageAsync(new FeedPageRequest(viewerId, Cursor: cursor, Limit: 50, View: view, Kinds: kinds)));
            ids.AddRange(page.Items.Select(card => card.Id));
            cursor = page.NextCursor;
            if (cursor is null)
                break;
        }

        return ids;
    }

    /// <summary>A person's card, written straight to Post (any missing author or published project is created).</summary>
    private async Task<string> SeedCardAsync(
        string id,
        string authorId,
        string? projectId,
        DateTime createdAt,
        FeedSubjectKind? subjectKind = null,
        string? subjectId = null,
        DateTime? lastActivityAt = null,
        string? activityState = null,
        int activityCount = 0,
        PostType type = PostType.POST)
    {
        await using var context = NewContext();
        if (!await context.Users.AnyAsync(user => user.id == authorId))
            context.Users.Add(NewUser(authorId));
        if (projectId is not null && !await context.Projects.AnyAsync(project => project.id == projectId))
            context.Projects.Add(NewProject(projectId, projectId, authorId, ProjectStatus.PUBLISHED, "MANUFACTURING"));
        await context.SaveChangesAsync();

        context.Posts.Add(new Post
        {
            id = id,
            authorId = authorId,
            projectId = projectId,
            type = type,
            visibility = PostVisibility.PUBLIC,
            content = $"Card {id}.",
            createdAt = createdAt,
            updatedAt = createdAt,
            subjectKind = subjectKind,
            subjectId = subjectId,
            lastActivityAt = lastActivityAt,
            activityState = activityState,
            activityCount = activityCount,
        });
        await context.SaveChangesAsync();
        return id;
    }

    /// <summary>A PROJECT card with one significant transition three hours ago, inside the boost window.</summary>
    private async Task<string> SeedRaisedAsync(string id, string authorId, string projectId, DateTime createdAt)
    {
        await SeedCardAsync(id, authorId, projectId, createdAt, FeedSubjectKind.PROJECT, projectId, createdAt, "PUBLISHED");
        await AddActivityAsync(id, "PROJECT", "PUBLISHED", authorId, DateTime.UtcNow.AddHours(-3));
        return id;
    }

    private async Task AddActivityAsync(string postId, string kind, string? state, string? actorId, DateTime occurredAt)
    {
        await using var context = NewContext();
        context.FeedActivities.Add(new FeedActivity
        {
            id = Guid.NewGuid().ToString(),
            postId = postId,
            kind = kind,
            state = state,
            actorId = actorId,
            occurredAt = occurredAt,
            sourceKey = $"{kind}:{postId}:{state}:{Guid.NewGuid():N}",
            createdAt = occurredAt,
        });
        await context.SaveChangesAsync();
    }

    private async Task BumpAsync(string postId, DateTime at)
    {
        await using var context = NewContext();
        await context.Database.ExecuteSqlRawAsync("UPDATE \"Post\" SET \"lastActivityAt\" = {0} WHERE id = {1}", at, postId);
    }

    private async Task EnsureProjectAsync(string id, string founder, IReadOnlyList<string>? members = null)
    {
        await using var context = NewContext();
        context.Projects.Add(NewProject(id, id, founder, ProjectStatus.PUBLISHED, "MANUFACTURING"));
        foreach (var member in members ?? [])
            context.ProjectMembers.Add(Member($"member-{id}-{member}", id, member));
        await context.SaveChangesAsync();
    }

    private async Task FollowPersonAsync(string followerId, string followingId)
    {
        await using var context = NewContext();
        context.UserFollows.Add(new UserFollow
        {
            id = Guid.NewGuid().ToString(),
            followerId = followerId,
            followingId = followingId,
            createdAt = DateTime.UtcNow,
        });
        await context.SaveChangesAsync();
    }
}
