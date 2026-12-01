namespace ArdaNova.Application.Feed;

using ArdaNova.Domain.Models.Enums;

/// <summary>
/// A feedable object whose cards have no <see cref="FeedSourceType"/> (the enum is a live Postgres type and this
/// slice ships no migration): its card is identified by (subjectKind, subjectId) alone. See Feed/AGENTS.md §S2.
/// </summary>
public abstract record FeedSubjectSource(string Id)
{
    public abstract FeedSubjectKind Kind { get; }

    public FeedSubjectRef Ref => new(Kind, Id);

    /// <summary>The source's own words that hashtags are read from.</summary>
    public string? Copy { get; init; }
}

/// <summary>A governance proposal; its page is open to whoever may see its project, except while it is a DRAFT.</summary>
public sealed record ProposalSource(
    string Id,
    string ProjectId,
    string CreatorId,
    string Title,
    ProposalType Type,
    ProposalStatus Status,
    int Quorum,
    int Threshold,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? VotingStart = null,
    ProjectStatus ProjectStatus = ProjectStatus.PUBLISHED,
    bool ProjectPublished = true)
    : FeedSubjectSource(Id)
{
    public override FeedSubjectKind Kind => FeedSubjectKind.PROPOSAL;
}

/// <summary>A shop product of a project.</summary>
public sealed record ProductSource(
    string Id,
    string ProjectId,
    string UserId,
    string Name,
    decimal Price,
    string? Category,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    ProjectStatus ProjectStatus = ProjectStatus.PUBLISHED,
    bool ProjectPublished = true)
    : FeedSubjectSource(Id)
{
    public override FeedSubjectKind Kind => FeedSubjectKind.PRODUCT;
}

/// <summary>A user account, as far as the "joined ArdaNova" card may show it: display name, avatar, bio. Never the email.</summary>
public sealed record MemberSource(
    string Id,
    string? Name,
    string? Image,
    string? Bio,
    DateTime? EmailVerified,
    DateTime CreatedAt,
    DateTime UpdatedAt)
    : FeedSubjectSource(Id)
{
    public override FeedSubjectKind Kind => FeedSubjectKind.MEMBER;
}
