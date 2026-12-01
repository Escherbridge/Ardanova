namespace ArdaNova.Application.Tests.Feed;

using ArdaNova.Application.Feed;
using ArdaNova.Domain.Models.Enums;
using FluentAssertions;
using TaskStatus = ArdaNova.Domain.Models.Enums.TaskStatus;

/// <summary>The pure branching of S2: which state an object is in, when a card moves, when it may bump, who earns a card.</summary>
public class FeedSubjectRulesTests
{
    private static readonly DateTime At = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    public static TheoryData<string, FeedSource, string> TaskStates() => new()
    {
        { "nobody has it", new ProjectTaskSource("t", "p", "o", "t", null, null, TaskStatus.TODO, At, At), "OPEN" },
        { "someone is assigned", new ProjectTaskSource("t", "p", "o", "t", null, "w", TaskStatus.TODO, At, At), "CLAIMED" },
        { "it is in progress", new ProjectTaskSource("t", "p", "o", "t", null, null, TaskStatus.IN_PROGRESS, At, At), "CLAIMED" },
        { "it is awaiting review", new ProjectTaskSource("t", "p", "o", "t", null, "w", TaskStatus.REVIEW, At, At), "IN_REVIEW" },
        { "its status says done", new ProjectTaskSource("t", "p", "o", "t", null, "w", TaskStatus.COMPLETED, At, At), "COMPLETED" },
        { "it has a completion date", new ProjectTaskSource("t", "p", "o", "t", At), "COMPLETED" },
    };

    [Theory]
    [MemberData(nameof(TaskStates))]
    public void ATasksState_FollowsItsRow(string because, FeedSource task, string expected)
        => FeedProjectionRules.FactsOf(task)!.State.Should().Be(expected, because);

    [Theory]
    [InlineData(null, "OPEN", null)]
    [InlineData("OPEN", "OPEN", null)]
    [InlineData("OPEN", "CLAIMED", "CLAIMED")]
    [InlineData("CLAIMED", "IN_REVIEW", "IN_REVIEW")]
    [InlineData("IN_REVIEW", "COMPLETED", "COMPLETED")]
    [InlineData("COMPLETED", "OPEN", "REOPENED")]
    [InlineData("COMPLETED", "CLAIMED", "CLAIMED")]
    [InlineData("REOPENED", "OPEN", null)]
    [InlineData("REOPENED", "CLAIMED", "CLAIMED")]
    public void ACard_MovesOnlyWhenItsObjectsStateChanged_AndAReopenedTaskIsNotMovedAgainForBeingOpen(
        string? stored, string desired, string? expected)
        => FeedProjectionRules.TransitionTarget(stored, desired).Should().Be(expected);

    [Theory]
    [InlineData(0, 6, true)]
    [InlineData(0, 5.99, false)]
    [InlineData(0, 100, true)]
    [InlineData(10, 4, false)]
    public void AFoldedEvent_BumpsOnlyOncePerCooldown_AndNeverBackwards(double lastHours, double eventHours, bool bumps)
    {
        var last = At.AddHours(lastHours);
        var occurred = At.AddHours(eventHours);

        FeedBump.Next(last, occurred, TimeSpan.FromHours(6)).Should().Be(bumps ? occurred : last);
    }

    public static TheoryData<string, MemberSource, bool> MemberRows() => new()
    {
        { "a verified account with a name", new MemberSource("u", "Nia", null, null, At, At, At), true },
        { "an account that never verified", new MemberSource("u", "Nia", null, null, null, At, At), false },
        { "an account with no display name", new MemberSource("u", null, null, null, At, At, At), false },
        { "an account whose name is blank", new MemberSource("u", "  ", null, null, At, At, At), false },
    };

    [Theory]
    [MemberData(nameof(MemberRows))]
    public void AMemberEarnsAJoinedCard_OnlyOnceSignUpIsCompleteAndTheyHaveANameToShow(string because, MemberSource member, bool earns)
    {
        (FeedProjectionRules.Enter(member) is not null).Should().Be(earns, because);
        (FeedProjectionRules.Retain(member) is not null).Should().Be(earns, "the same rule decides when a stored card must go");
    }

    [Fact]
    public void AMemberCard_ShowsOnlyNameAvatarAndTheBiosFirstLine()
    {
        var member = new MemberSource("u", "Nia", "https://img/n.png", "Beekeeper.\nPhone 555-0100 on the second line", At, At, At);

        var card = FeedProjectionRules.Enter(member)!;

        card.Subject!.Ref.Should().Be(new FeedSubjectRef(FeedSubjectKind.MEMBER, "u"));
        card.Subject.Snapshot.Should().Contain("Beekeeper.").And.NotContain("555-0100").And.NotContain("example");
        card.AuthorId.Should().Be("u");
        card.Targets.Should().Be(new FeedEnvelopeTargets());
    }

    [Theory]
    [InlineData(ProposalStatus.DRAFT, false, false)]
    [InlineData(ProposalStatus.ACTIVE, true, true)]
    [InlineData(ProposalStatus.PASSED, true, true)]
    [InlineData(ProposalStatus.REJECTED, true, true)]
    [InlineData(ProposalStatus.EXECUTED, true, true)]
    [InlineData(ProposalStatus.EXPIRED, false, true)]
    [InlineData(ProposalStatus.CANCELLED, false, false)]
    public void AProposal_FollowsTheGovernancePagesVisibility_DraftIsPrivateTheRestPublicOnTheirProject(
        ProposalStatus status, bool enters, bool retained)
    {
        var proposal = new ProposalSource("pr", "p", "creator", "Second door", ProposalType.GOVERNANCE, status, 10, 50, At, At);

        (FeedProjectionRules.Enter(proposal) is not null).Should().Be(enters);
        (FeedProjectionRules.Retain(proposal) is not null).Should().Be(retained);
        FeedProjectionRules.TargetsOf(proposal).Should().Be(new FeedEnvelopeTargets(ProjectId: "p"));
    }

    [Theory]
    [InlineData(true, "LISTED", true)]
    [InlineData(false, "UNLISTED", false)]
    public void AProduct_EntersWhileListed_AndKeepsItsCardSayingUnlistedAfterwards(bool active, string state, bool enters)
    {
        var product = new ProductSource("pd", "p", "owner", "Board", 12.5m, null, active, At, At);

        (FeedProjectionRules.Enter(product) is not null).Should().Be(enters);
        FeedProjectionRules.Retain(product).Should().Be(PostVisibility.PUBLIC);
        FeedProjectionRules.FactsOf(product)!.State.Should().Be(state);
    }

    [Fact]
    public void AnEditSoonAfterListing_IsTheListing_ALaterOneIsAnUpdateKeyedByWhenItHappened()
    {
        var created = new ProductSource("pd", "p", "owner", "Board", 12.5m, null, true, At, At.AddSeconds(30));
        var edited = created with { UpdatedAt = At.AddHours(3) };

        FeedProjectionRules.ActivitiesOf(created).Should().BeEmpty();
        FeedProjectionRules.ActivitiesOf(edited).Should().ContainSingle()
            .Which.SourceKey.Should().Be(FeedActivityKeys.State(new FeedSubjectRef(FeedSubjectKind.PRODUCT, "pd"), "UPDATED", At.AddHours(3)));
    }

    [Fact]
    public void ASnapshot_IsTheSameWhateverStateTheStoreAddedToIt()
    {
        var facts = FeedProjectionRules.FactsOf(new ProjectTaskSource("t", "p", "o", "Doors", null))!;
        var stored = FeedSnapshots.WithState(facts.Snapshot, "CLAIMED");

        FeedSnapshots.SameFacts(stored, facts.Snapshot).Should().BeTrue();
        FeedSnapshots.SameFacts(stored, facts.Snapshot.Replace("Doors", "Windows")).Should().BeFalse();
        FeedSnapshots.SameFacts(null, facts.Snapshot).Should().BeFalse();
    }
}
