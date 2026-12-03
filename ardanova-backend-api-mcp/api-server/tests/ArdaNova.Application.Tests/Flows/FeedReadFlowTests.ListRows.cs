namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Feed;
using ArdaNova.Application.Tests.Support;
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
}
