namespace ArdaNova.Application.Tests.Feed;

using ArdaNova.Application.Feed;
using ArdaNova.Domain.Models.Enums;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

/// <summary>The S4 pure logic with real branching: the state boost, its configuration fallbacks, and the filter parse.</summary>
public sealed class FeedRankingOptionsTests
{
    private static FeedRankingOptions From(params (string Key, string Value)[] settings)
        => FeedRankingOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(setting => setting.Key, setting => (string?)setting.Value))
            .Build());

    [Fact]
    public void NoConfiguration_IsQuarterPerTransition_SevenDays_CappedAtThree()
    {
        var options = From();

        options.StateBoostPerTransition.Should().Be(0.25);
        options.StateBoostWindow.Should().Be(TimeSpan.FromDays(7));
        options.StateBoostCap.Should().Be(3);
    }

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(1, 1.25)]
    [InlineData(3, 1.75)]
    [InlineData(4, 1.75)]
    [InlineData(40, 1.75)]
    [InlineData(-2, 1.0)]
    public void TheBoost_GrowsPerTransition_ThenStopsAtTheCap(int transitions, double expected)
        => FeedRankingOptions.Default.StateBoost(transitions).Should().Be(expected);

    [Fact]
    public void ValidConfiguration_IsUsed()
    {
        var options = From(
            ("Feed:StateBoostPerTransition", "0.5"), ("Feed:StateBoostWindow", "2.00:00:00"), ("Feed:StateBoostCap", "2"));

        options.StateBoostPerTransition.Should().Be(0.5);
        options.StateBoostWindow.Should().Be(TimeSpan.FromDays(2));
        options.StateBoost(9).Should().Be(2.0);
    }

    [Theory]
    [InlineData("Feed:StateBoostPerTransition", "lots")]
    [InlineData("Feed:StateBoostPerTransition", "-1")]
    [InlineData("Feed:StateBoostPerTransition", "NaN")]
    [InlineData("Feed:StateBoostWindow", "soon")]
    [InlineData("Feed:StateBoostWindow", "00:00:00")]
    [InlineData("Feed:StateBoostWindow", "-1.00:00:00")]
    [InlineData("Feed:StateBoostWindow", "9999.00:00:00")]
    [InlineData("Feed:StateBoostCap", "-1")]
    [InlineData("Feed:StateBoostCap", "three")]
    [InlineData("Feed:StateBoostCap", "1000")]
    public void AnInvalidValue_FallsBackToTheDefault_NeverThrows(string key, string value)
        => From((key, value)).Should().Be(FeedRankingOptions.Default);

    [Theory]
    [InlineData(null, null, "", FeedView.All)]
    [InlineData("needs-you", null, "needs-you", FeedView.NeedsYou)]
    [InlineData("MINE", "", "mine", FeedView.Mine)]
    [InlineData("sideways", null, "", FeedView.All)]
    [InlineData(null, "task, PROJECT,hologram,TASK", "all;PROJECT,TASK", FeedView.All)]
    [InlineData("following", "hologram", "following", FeedView.Following)]
    [InlineData(null, "NOTE,PROJECT,TASK,OPPORTUNITY,EVENT,GUILD,PROPOSAL,PRODUCT,MEMBER", "", FeedView.All)]
    public void TheFilter_ParsesTolerantly_AndKeysTheCursor(string? view, string? kinds, string key, FeedView expectedView)
    {
        var filter = FeedFilter.Parse(view, kinds);

        filter.View.Should().Be(expectedView);
        filter.Key.Should().Be(key);
    }

    [Fact]
    public void ListingOnlyUnknownKinds_FiltersNothing_AndListingKnownOnesDoes()
    {
        FeedFilter.Parse(null, "hologram").Kinds.Should().BeEmpty();
        FeedFilter.Parse(null, "TASK,hologram").Kinds.Should().Equal(FeedSubjectKind.TASK);
    }
}
