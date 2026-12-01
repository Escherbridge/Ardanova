namespace ArdaNova.Application.Feed;

using ArdaNova.Domain.Models.Enums;

/// <summary>Dispatch for the kinds whose cards have no source type; the per-kind rules live in the .Members/.Governance/.Products files.</summary>
public static partial class FeedProjectionRules
{
    /// <summary>The envelope a subject-only source should have, or null while it should have none.</summary>
    public static FeedEnvelope? Enter(FeedSubjectSource source) => source switch
    {
        MemberSource member => EnterMember(member),
        ProposalSource proposal => EnterProposal(proposal),
        ProductSource product => EnterProduct(product),
        _ => throw new ArgumentOutOfRangeException(nameof(source), source.Kind, "No feed rule for this subject."),
    };

    /// <summary>The audience a stored card of this subject keeps, or null when it must be withdrawn. Never wider on privacy than <see cref="Enter(FeedSubjectSource)"/>.</summary>
    public static PostVisibility? Retain(FeedSubjectSource source) => source switch
    {
        MemberSource member => RetainMember(member),
        ProposalSource proposal => RetainProposal(proposal),
        ProductSource product => RetainProduct(product),
        _ => null,
    };

    /// <summary>The rows a subject-only card points at now; a member card points at none.</summary>
    public static FeedEnvelopeTargets TargetsOf(FeedSubjectSource source) => source switch
    {
        MemberSource => new FeedEnvelopeTargets(),
        ProposalSource proposal => new FeedEnvelopeTargets(ProjectId: proposal.ProjectId),
        ProductSource product => new FeedEnvelopeTargets(ProjectId: product.ProjectId),
        _ => throw new ArgumentOutOfRangeException(nameof(source), source.Kind, "No feed targets for this subject."),
    };

    public static string[] HashtagsOf(FeedSubjectSource source) => Hashtags.Extract(source.Copy);

    public static FeedCardFacts? FactsOf(FeedSubjectSource source) => source switch
    {
        MemberSource member => MemberFacts(member),
        ProposalSource proposal => ProposalFacts(proposal),
        ProductSource product => ProductFacts(product),
        _ => null,
    };

    /// <summary>History a subject-only source folds into its own card (a product edit).</summary>
    public static IReadOnlyList<FeedActivityWrite> ActivitiesOf(FeedSubjectSource source)
        => source is ProductSource product ? ProductActivities(product) : [];

    private static FeedEnvelope SubjectEnvelope(
        PostType type,
        FeedSubjectSource source,
        PostVisibility visibility,
        string authorId,
        DateTime occurredAt,
        string? title,
        string content,
        FeedCardFacts facts)
        => new(type, null, visibility, authorId, occurredAt, title, content, null, TargetsOf(source),
            HashtagsOf(source), InitialSubject(facts));
}
