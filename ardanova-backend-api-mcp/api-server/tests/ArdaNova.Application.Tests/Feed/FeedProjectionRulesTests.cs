namespace ArdaNova.Application.Tests.Feed;

using System.Text.RegularExpressions;
using ArdaNova.Application.Feed;
using ArdaNova.Domain.Models.Enums;
using FluentAssertions;

/// <summary>The mapping table from Application/Feed/AGENTS.md, as rows: who sees a card, and when a card must go.</summary>
public class FeedProjectionRulesTests
{
    private static readonly DateTime At = new(2026, 10, 27, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>The client's verify-product-vocabulary list, for the copy the BFF writes itself.</summary>
    private static readonly Regex MachineryOrMoneyWord = new(
        @"\b(token|tokens|tokenomics|wallet|block ?chain|on[- ]?chain|off[- ]?chain|mint|mints|minted|minting|burn|burns|burned|nft|crypto|cryptocurrency|algorand|asa|gas fee|transaction hash|tx hash|web3|defi|dapp)\b",
        RegexOptions.IgnoreCase);

    /// <summary>One eligible row per FeedSourceType: a new kind without a rule fails here first.</summary>
    private static FeedSource EligibleSourceOf(FeedSourceType kind) => kind switch
    {
        FeedSourceType.PROJECT => new ProjectLaunchSource("p1", "Solar barn", "owner", At),
        FeedSourceType.PROJECT_UPDATE => new ProjectUpdateSource("u1", "p1", "owner", "Roof is on", At),
        FeedSourceType.PROJECT_MILESTONE => new ProjectMilestoneSource("m1", "p1", "owner", "Foundation", At),
        FeedSourceType.PROJECT_TASK => new ProjectTaskSource("t1", "p1", "owner", "Order timber", At),
        FeedSourceType.PROJECT_TOKEN_CONFIG => new ProjectFundingSource("c1", "p1", "owner", "Solar barn", 1000, 600, At),
        FeedSourceType.PROJECT_MEMBER => new ProjectMemberSource("pm1", "p1", "owner", "Solar barn", "member", At),
        FeedSourceType.PROJECT_COMMENT => new ProjectCommentSource("pc1", "p1", "member", null, CommentTargetType.PROJECT, "p1", At),
        FeedSourceType.GUILD => new GuildFoundedSource("g1", "Timber guild", "owner", At),
        FeedSourceType.GUILD_UPDATE => new GuildUpdateSource("gu1", "g1", "owner", "New kiln", At),
        FeedSourceType.GUILD_MEMBER => new GuildMemberSource("gm1", "g1", "owner", "Timber guild", "member", At),
        FeedSourceType.OPPORTUNITY => new OpportunitySource("o1", "Carpenter", "owner", OpportunityStatus.OPEN, "p1", null, At),
        FeedSourceType.OPPORTUNITY_UPDATE => new OpportunityUpdateSource("ou1", "o1", "owner", "Shortlist", At, OpportunityStatus.OPEN, "p1", null),
        FeedSourceType.OPPORTUNITY_COMMENT => new OpportunityCommentSource("oc1", "o1", "member", null, At, OpportunityStatus.OPEN, "p1", null),
        FeedSourceType.EVENT => new EventSource("e1", "Barn raising", "owner", EventStatus.SCHEDULED, EventVisibility.PUBLIC, "p1", null, At, At),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Add an eligible row for this new source kind."),
    };

    public static TheoryData<FeedSourceType> EverySourceKind()
    {
        var data = new TheoryData<FeedSourceType>();
        foreach (var kind in Enum.GetValues<FeedSourceType>())
            data.Add(kind);
        return data;
    }

    [Theory]
    [MemberData(nameof(EverySourceKind))]
    public void EverySourceKind_ProjectsOneEnvelopeKeyedByItsRow_OrFoldsIntoItsParent_InPlainProductLanguage(FeedSourceType kind)
    {
        var source = EligibleSourceOf(kind);
        if (FeedProjectionRules.FoldsIntoParent(kind))
        {
            FeedProjectionRules.Enter(source).Should().BeNull("history is folded into its parent's card, never a card of its own");
            FeedProjectionRules.ActivitiesOf(source).Should().ContainSingle(
                "a milestone, a funding mark and a joined member each leave one row on the parent's card");
            return;
        }

        var envelope = FeedProjectionRules.Enter(source);

        envelope.Should().NotBeNull();
        envelope!.Key!.Value.SourceType.Should().Be(kind);
        FeedProjectionRules.RowIdOf(envelope.Key!.Value).Should().Be(EligibleSourceOf(kind).Id,
            "the sweep finds a card's source through this id");
        MachineryOrMoneyWord.IsMatch(envelope.Content).Should().BeFalse(
            $"'{envelope.Content}' is member-facing copy and must say funds or units, never the machinery");
        envelope.Type.Should().NotBe(PostType.POST, "a projected card is never mistaken for a person's post");
    }

    public static TheoryData<string, FeedSource, PostVisibility?> AudienceRows() => new()
    {
        { "project-level talk is public", new ProjectCommentSource("c", "p", "a", null, CommentTargetType.PROJECT, "p", At), PostVisibility.PUBLIC },
        { "milestone talk is public", new ProjectCommentSource("c", "p", "a", null, CommentTargetType.MILESTONE, "m", At), PostVisibility.PUBLIC },
        { "backlog-item talk stays with the team", new ProjectCommentSource("c", "p", "a", null, CommentTargetType.PBI, "b", At), PostVisibility.PROJECT_MEMBERS },
        { "task talk stays with the team", new ProjectCommentSource("c", "p", "a", null, CommentTargetType.TASK, "t", At), PostVisibility.PROJECT_MEMBERS },
        { "epic talk stays with the team", new ProjectCommentSource("c", "p", "a", null, CommentTargetType.EPIC, "e", At), PostVisibility.PROJECT_MEMBERS },
        { "a reply lives in its native thread", new ProjectCommentSource("c", "p", "a", "parent", CommentTargetType.PROJECT, "p", At), null },
        { "an opportunity reply lives in its native thread", new OpportunityCommentSource("c", "o", "a", "parent", At, OpportunityStatus.OPEN, null, null), null },
        { "talk on a draft opportunity stays private", new OpportunityCommentSource("c", "o", "a", null, At, OpportunityStatus.DRAFT, null, null), null },
        { "an update on a draft opportunity stays private", new OpportunityUpdateSource("u", "o", "a", "t", At, OpportunityStatus.DRAFT, null, null), null },
        { "a draft opportunity is never opened", new OpportunitySource("o", "t", "a", OpportunityStatus.DRAFT, null, null, At), null },
        { "an opportunity under review was not just opened", new OpportunitySource("o", "t", "a", OpportunityStatus.IN_REVIEW, null, null, At), null },
        { "an open task is a card the moment it exists", new ProjectTaskSource("t", "p", "owner", "t", null), PostVisibility.PUBLIC },
        { "a public event is public", Event(EventStatus.SCHEDULED, EventVisibility.PUBLIC), PostVisibility.PUBLIC },
        { "a live event is still on", Event(EventStatus.LIVE, EventVisibility.PUBLIC), PostVisibility.PUBLIC },
        { "a project-members event keeps its audience", Event(EventStatus.SCHEDULED, EventVisibility.PROJECT_MEMBERS, projectId: "p"), PostVisibility.PROJECT_MEMBERS },
        { "a guild-members event keeps its audience", Event(EventStatus.SCHEDULED, EventVisibility.GUILD_MEMBERS, guildId: "g"), PostVisibility.GUILD_MEMBERS },
        { "a members-only event with no scope has no audience", Event(EventStatus.SCHEDULED, EventVisibility.GUILD_MEMBERS), null },
        { "an invite-only event is never projected", Event(EventStatus.SCHEDULED, EventVisibility.INVITE_ONLY, projectId: "p"), null },
        { "nor while it is live", Event(EventStatus.LIVE, EventVisibility.INVITE_ONLY), null },
        { "a draft event is not scheduled", Event(EventStatus.DRAFT, EventVisibility.PUBLIC), null },
        { "the founder is not news on their own project", new ProjectMemberSource("m", "p", "owner", "t", "owner", At), null },
        { "the owner is not news in their own guild", new GuildMemberSource("m", "g", "owner", "t", "owner", At), null },
        { "an unfinished milestone has no card", new ProjectMilestoneSource("m", "p", "owner", "t", null), null },
        { "an unpublished project has not launched", new ProjectLaunchSource("p", "t", "owner", null), null },
    };

    [Theory]
    [MemberData(nameof(AudienceRows))]
    public void EachSource_EntersTheFeedOnlyForItsOwnAudience(string because, FeedSource source, PostVisibility? expected)
    {
        PostVisibility? audience = FeedProjectionRules.Enter(source)?.Visibility;

        audience.Should().Be(expected, because);
    }

    public static TheoryData<string, FeedSource, PostVisibility?> RetentionRows() => new()
    {
        { "an opportunity that later closed did open", new OpportunitySource("o", "t", "a", OpportunityStatus.CLOSED, null, null, At), PostVisibility.PUBLIC },
        { "an opportunity sent back to draft leaves", new OpportunitySource("o", "t", "a", OpportunityStatus.DRAFT, null, null, At), null },
        { "a finished event did happen", Event(EventStatus.COMPLETED, EventVisibility.PUBLIC), PostVisibility.PUBLIC },
        { "a cancelled event leaves", Event(EventStatus.CANCELLED, EventVisibility.PUBLIC), null },
        { "an event made invite-only leaves", Event(EventStatus.SCHEDULED, EventVisibility.INVITE_ONLY), null },
        { "an event narrowed to its guild follows it", Event(EventStatus.SCHEDULED, EventVisibility.GUILD_MEMBERS, guildId: "g"), PostVisibility.GUILD_MEMBERS },
        { "a reopened task keeps its card", new ProjectTaskSource("t", "p", "owner", "t", null), PostVisibility.PUBLIC },
        { "a funding mark is history, so no card of its own is retained", new ProjectFundingSource("c", "p", "owner", "t", 1000, 10, At), null },
        { "a legacy milestone card is withdrawn", new ProjectMilestoneSource("m", "p", "owner", "t", At), null },
    };

    [Theory]
    [MemberData(nameof(RetentionRows))]
    public void AStoredCard_StaysOnlyWhileItsSourceStillEarnsIt(string because, FeedSource source, PostVisibility? expected)
        => FeedProjectionRules.Retain(source).Should().Be(expected, because);

    public static TheoryData<string, FeedSource, string> CreditRows() => new()
    {
        { "an assigned task credits whoever did it", new ProjectTaskSource("t", "p", "founder", "t", At, "worker"), "worker" },
        { "an unassigned task credits the founder", new ProjectTaskSource("t", "p", "founder", "t", At), "founder" },
    };

    [Theory]
    [MemberData(nameof(CreditRows))]
    public void FinishedWork_IsCreditedToTheAssignee_ElseTheFounder(string because, FeedSource source, string expected)
        => FeedProjectionRules.Enter(source)!.AuthorId.Should().Be(expected, because);

    [Theory]
    [InlineData("worker", "worker")]
    [InlineData(null, "founder")]
    public void AMilestone_IsFoldedIntoItsProject_CreditingWhoeverDidIt(string? assignee, string expectedActor)
    {
        var activity = FeedProjectionRules.ActivitiesOf(new ProjectMilestoneSource("m", "p", "founder", "t", At, assignee))
            .Should().ContainSingle().Subject;

        activity.Subject.Should().Be(new FeedSubjectRef(FeedSubjectKind.PROJECT, "p"));
        activity.ActorId.Should().Be(expectedActor);
        activity.SourceKey.Should().Be("PROJECT:p:MILESTONE_COMPLETED:m");
    }

    [Theory]
    [InlineData(1000, 0, null)]
    [InlineData(1000, 249.99, null)]
    [InlineData(1000, 250, 25)]
    [InlineData(1000, 600, 50)]
    [InlineData(1000, 999.99, 75)]
    [InlineData(1000, 1000, 100)]
    [InlineData(1000, 4000, 100)]
    [InlineData(0, 500, null)]
    [InlineData(1000, -5, null)]
    public void FundingProgress_IsTheHighestMarkReached(double goal, double raised, int? expected)
        => FeedProjectionRules.HighestFundingThreshold(goal, raised).Should().Be(expected);

    [Fact]
    public void AFundingMark_IsFoldedIntoItsProject_CarryingOnlyThePercent()
    {
        var source = new ProjectFundingSource("cfg-1", "p1", "owner", "Solar barn", 1234.56, 700.01, At);

        FeedProjectionRules.Enter(source).Should().BeNull();
        var activity = FeedProjectionRules.ActivitiesOf(source).Should().ContainSingle().Subject;

        activity.Subject.Should().Be(new FeedSubjectRef(FeedSubjectKind.PROJECT, "p1"));
        activity.State.Should().Be("FUNDING_50");
        activity.SourceKey.Should().Be("PROJECT:p1:FUNDING_50");
        $"{activity.Kind}{activity.State}{activity.SourceKey}".Should().NotContain("1234.56").And.NotContain("700.01");
    }

    private static EventSource Event(
        EventStatus status,
        EventVisibility visibility,
        string? projectId = null,
        string? guildId = null)
        => new("e", "t", "organizer", status, visibility, projectId, guildId, At, At);
    [Theory]
    [InlineData(ProjectStatus.PUBLISHED, 1)]
    [InlineData(ProjectStatus.DRAFT, 0)]
    public void AProjectAssignedToAGuild_WritesGuildActivityOnlyWhileItIsNotADraft(ProjectStatus status, int expected)
    {
        // A cancelled project can go back to DRAFT with publishedAt still set; it must not announce itself on the public guild card.
        var project = new ProjectLaunchSource("p", "Barn", "owner", At, AssignedGuildId: "guild-1", UpdatedAt: At, Status: status);

        FeedProjectionRules.ActivitiesOf(project).Should().HaveCount(expected);
    }

}
