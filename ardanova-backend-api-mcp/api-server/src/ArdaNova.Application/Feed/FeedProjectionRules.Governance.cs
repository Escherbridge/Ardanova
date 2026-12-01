namespace ArdaNova.Application.Feed;

using System.Text.Json;
using ArdaNova.Domain.Models.Enums;

/// <summary>
/// Proposal cards. Visibility copies <c>GovernanceService.VisibleProposals</c> (Services/AGENTS.md §Governance
/// visibility): the project must be visible, and only a DRAFT proposal is private. So a non-draft proposal's card is
/// PUBLIC and carries its project as target, which is what hides it from strangers while the project is a draft.
/// </summary>
public static partial class FeedProjectionRules
{
    private static FeedEnvelope? EnterProposal(ProposalSource proposal)
        => proposal.Status is ProposalStatus.ACTIVE or ProposalStatus.PASSED or ProposalStatus.REJECTED or ProposalStatus.EXECUTED
            && ProposalFacts(proposal) is { } facts
            ? SubjectEnvelope(PostType.PROPOSAL, proposal, Scoped(PostVisibility.PUBLIC, proposal.ProjectId, proposal.ProjectPublished), proposal.CreatorId,
                proposal.VotingStart ?? proposal.CreatedAt, proposal.Title, FeedEnvelopeCopy.ProposalOpened, facts)
            : null;

    /// <summary>A proposal that lapsed (EXPIRED) stays on its page and keeps its card; a DRAFT or CANCELLED one has none.</summary>
    private static PostVisibility? RetainProposal(ProposalSource proposal)
        => proposal.Status is ProposalStatus.DRAFT or ProposalStatus.CANCELLED
            ? null
            : Scoped(PostVisibility.PUBLIC, proposal.ProjectId, proposal.ProjectPublished);

    private static FeedCardFacts? ProposalFacts(ProposalSource proposal)
    {
        var state = proposal.Status switch
        {
            ProposalStatus.ACTIVE => FeedStates.Opened,
            ProposalStatus.PASSED => FeedStates.Passed,
            ProposalStatus.REJECTED => FeedStates.Rejected,
            ProposalStatus.EXECUTED => FeedStates.Executed,
            ProposalStatus.EXPIRED => FeedStates.Expired,
            _ => null,
        };
        if (state is null)
            return null;

        var openedAt = proposal.VotingStart ?? proposal.CreatedAt;
        var changedAt = state == FeedStates.Opened ? openedAt : proposal.UpdatedAt;
        return new FeedCardFacts(
            proposal.Ref,
            state,
            JsonSerializer.Serialize(new
            {
                title = proposal.Title,
                type = proposal.Type.ToString(),
                quorum = proposal.Quorum,
                threshold = proposal.Threshold,
            }),
            changedAt, changedAt, proposal.CreatorId, null);
    }
}
