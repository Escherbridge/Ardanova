namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Feed;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

/// <summary>List rows on the same card: a list page asks for its objects' feed posts in one batch. See Application/Feed/AGENTS.md section List rows.</summary>
public sealed partial class FeedReadFlowTests
{
    [PostgresFact]
    public async Task AListPage_GetsEachObjectsPostIdCountersFollowAndActivity_AndAnObjectWithNoPostIsAbsent()
    {
        var at = DateTime.UtcNow.AddHours(-2);
        var barnCard = await SeedCardAsync("card-list-barn", Fern, BarnId, at, FeedSubjectKind.PROJECT, BarnId, at, "PUBLISHED");
        await using (var context = NewContext())
        {
            await context.Posts.Where(post => post.id == barnCard)
                .ExecuteUpdateAsync(set => set.SetProperty(post => post.likesCount, 5).SetProperty(post => post.commentsCount, 2));
        }

        await AddActivityAsync(barnCard, "STATE", "PUBLISHED", Fern, at);
        await FollowProjectAsync(Ada, BarnId);
        await EnsureProjectAsync("project-no-post", Fern);

        var request = new FeedSocialRequest(Ada, "PROJECT", [BarnId, "project-no-post"]);
        var asFollower = Succeeded(await Feed().GetSocialAsync(request)).Items;

        var barn = asFollower.Should().ContainSingle("the project with no feed post is absent, so its row shows no social controls").Subject;
        barn.SubjectId.Should().Be(BarnId);
        barn.PostId.Should().Be(barnCard, "the id a like, reply or Follow acts on is the card's, not the project's");
        barn.Counters.Likes.Should().Be(5);
        barn.Counters.Replies.Should().Be(2);
        barn.Viewer.IsFollowing.Should().BeTrue();
        barn.Project!.Id.Should().Be(BarnId);
        barn.Activity.Count.Should().Be(1);

        Succeeded(await Feed().GetSocialAsync(request with { ViewerId = Sol })).Items.Single().Viewer.IsFollowing
            .Should().BeFalse("Follow state is the reader's own");
        Succeeded(await Feed().GetSocialAsync(request with { ViewerId = null })).Items.Single().PostId
            .Should().Be(barnCard, "a signed-out reader sees the same public post, with no follow");
    }

    [PostgresFact]
    public async Task AListPage_IssuesTheSameNumberOfQueries_ForOneObjectOrTwelve()
    {
        var at = DateTime.UtcNow.AddHours(-2);
        var ids = new List<string>();
        for (var index = 0; index < 12; index++)
        {
            var projectId = $"project-list-{index}";
            await SeedCardAsync($"card-list-{index}", Fern, projectId, at, FeedSubjectKind.PROJECT, projectId, at, "PUBLISHED");
            ids.Add(projectId);
        }

        var one = new SqlRecorder();
        Succeeded(await Feed(one).GetSocialAsync(new FeedSocialRequest(Ada, "PROJECT", ids.Take(1).ToArray()))).Items.Should().HaveCount(1);
        var twelve = new SqlRecorder();
        Succeeded(await Feed(twelve).GetSocialAsync(new FeedSocialRequest(Ada, "PROJECT", ids))).Items.Should().HaveCount(12);

        twelve.Commands.Count.Should().Be(one.Commands.Count, "every read is one batch for the page, never one per row");
    }

    [PostgresFact]
    public async Task ADraftProjectsPost_IsNotHandedToAStranger_ButIsToItsTeam()
    {
        var at = DateTime.UtcNow.AddHours(-2);
        await SeedCardAsync("card-list-draft", Fern, DraftId, at, FeedSubjectKind.PROJECT, DraftId, at, "DRAFT");
        var request = new FeedSocialRequest(Sol, "PROJECT", [DraftId]);

        Succeeded(await Feed().GetSocialAsync(request)).Items.Should().BeEmpty();
        Succeeded(await Feed().GetSocialAsync(request with { ViewerId = Tam })).Items.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task AnObjectTheReaderMayNotRead_IsIndistinguishableFromNoObject_ForEveryGate()
    {
        var at = DateTime.UtcNow.AddHours(-2);
        var hiding = HidingQa;
        await AddVerifiedUserAsync(QaAna);

        // Each case: a card the stranger (Sol) must not be told about, and the move that makes it readable again (the control).
        await SeedCardAsync("card-gate-hidden", QaAna, "project-gate-hidden", at, FeedSubjectKind.PROJECT, "project-gate-hidden", at, "PUBLISHED");
        await SeedCardAsync("card-gate-private", Fern, "project-gate-private", at, FeedSubjectKind.PROJECT, "project-gate-private", at, "PUBLISHED", visibility: PostVisibility.PRIVATE);
        var moderated = await SeedCardAsync("card-gate-moderated", Fern, "project-gate-moderated", at, FeedSubjectKind.PROJECT, "project-gate-moderated", at, "PUBLISHED");
        await AddActivityAsync(moderated, "MODERATED", null, Fern, at.AddMinutes(1));
        var retracted = await SeedCardAsync("card-gate-retracted", Fern, "project-gate-retracted", at, FeedSubjectKind.PROJECT, "project-gate-retracted", at, "PUBLISHED");
        await using (var context = NewContext())
            await context.Posts.Where(post => post.id == retracted).ExecuteUpdateAsync(set => set.SetProperty(post => post.retractedAt, at));
        // A guild card whose guild row is gone (a non-project kind: the "still exists" re-check, not a project rule).
        await SeedCardAsync("card-gate-vanished", Fern, null, at, FeedSubjectKind.GUILD, "guild-gate-vanished", type: PostType.GUILD_FOUNDED);

        async Task<int> Seen(FeedSubjectKind kind, string id, FeedService? feed = null, string? viewer = Sol)
            => Succeeded(await (feed ?? Feed()).GetSocialAsync(new FeedSocialRequest(viewer, kind.ToString(), [id]))).Items.Count;

        (await Seen(FeedSubjectKind.PROJECT, "project-gate-hidden", Feed(hiding))).Should().Be(0, "a hidden account's objects reach nobody else");
        (await Seen(FeedSubjectKind.PROJECT, "project-gate-hidden", Feed(hiding), viewer: null)).Should().Be(0);
        (await Seen(FeedSubjectKind.PROJECT, "project-gate-private")).Should().Be(0);
        (await Seen(FeedSubjectKind.PROJECT, "project-gate-moderated")).Should().Be(0);
        (await Seen(FeedSubjectKind.PROJECT, "project-gate-retracted")).Should().Be(0);
        (await Seen(FeedSubjectKind.GUILD, "guild-gate-vanished")).Should().Be(0);
        (await Seen(FeedSubjectKind.PROJECT, "project-never-existed")).Should().Be(0, "the answer is the same as for an object that never existed");

        // Controls: the gate is what hid them, not a broken fixture.
        (await Seen(FeedSubjectKind.PROJECT, "project-gate-hidden")).Should().Be(1, "without the directory rule the card is readable");
        (await Seen(FeedSubjectKind.PROJECT, "project-gate-hidden", Feed(hiding), viewer: QaAna)).Should().Be(1, "its own author still reads it");
        (await Seen(FeedSubjectKind.PROJECT, "project-gate-private", viewer: Fern)).Should().Be(1);
        await AddActivityAsync(moderated, "MODERATION_LIFTED", null, Fern, at.AddMinutes(2));
        (await Seen(FeedSubjectKind.PROJECT, "project-gate-moderated")).Should().Be(1);
        await using (var context = NewContext())
        {
            await context.Posts.Where(post => post.id == retracted).ExecuteUpdateAsync(set => set.SetProperty(post => post.retractedAt, (DateTime?)null));
            context.Guilds.Add(new Guild
            {
                id = "guild-gate-vanished", name = "Back again", slug = "back-again", ownerId = Fern, description = "Empty.",
                email = "back@guild.example", createdAt = at, updatedAt = at,
            });
            await context.SaveChangesAsync();
        }

        (await Seen(FeedSubjectKind.PROJECT, "project-gate-retracted")).Should().Be(1);
        (await Seen(FeedSubjectKind.GUILD, "guild-gate-vanished")).Should().Be(1);
    }

    [PostgresFact]
    public async Task AMalformedRequest_IsRefused_NumericKindsIncluded()
    {
        var tooMany = Enumerable.Range(0, FeedService.MaxSocialSubjects + 1).Select(index => $"id-{index}").ToArray();

        foreach (var (kind, subjectIds) in new (string? Kind, string[] Ids)[]
                 {
                     ("4", ["a"]), ("NOTE", ["a"]), ("MEMBER", ["a"]), ("project", ["a"]), (null, ["a"]),
                     ("PROJECT", tooMany), ("PROJECT", [new string('x', 101)]), ("PROJECT", ["a b"]), ("PROJECT", ["a;drop"]),
                 })
            (await Feed().GetSocialAsync(new FeedSocialRequest(Sol, kind, subjectIds))).IsSuccess.Should().BeFalse($"{kind} {subjectIds[0]}");
    }

    [PostgresFact]
    public async Task LikingByPostId_IsRefusedForAPostTheReaderCannotSee_LikeAnyOtherLookup()
    {
        var at = DateTime.UtcNow.AddHours(-2);
        await AddVerifiedUserAsync(QaAna);
        var hidden = await SeedCardAsync("card-like-hidden", QaAna, "project-like-hidden", at, FeedSubjectKind.PROJECT, "project-like-hidden", at, "PUBLISHED");
        var moderated = await SeedCardAsync("card-like-moderated", Fern, "project-like-moderated", at, FeedSubjectKind.PROJECT, "project-like-moderated", at, "PUBLISHED");
        await AddActivityAsync(moderated, "MODERATED", null, Fern, at.AddMinutes(1));

        await using var context = NewContext();
        (await Posts(context).LikeAsync(hidden, Sol)).IsSuccess.Should().BeTrue("control: without the directory rule the post is readable");
        (await RealServiceGraph.Posts(context, Mapper, directory: HidingQa).LikeAsync(hidden, Ada)).Type.Should().Be(ResultType.NotFound, "a hidden account's post reads as missing");
        (await Posts(context).LikeAsync(moderated, Sol)).Type.Should().Be(ResultType.NotFound, "a moderated post cannot be acted on by a stranger");
        (await Posts(context).LikeAsync(moderated, Fern)).IsSuccess.Should().BeTrue("its author keeps their own access");
    }
}
