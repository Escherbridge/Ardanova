namespace ArdaNova.Application.DTOs;

/// <summary>One page of the infinite ranked feed; a null NextCursor means nothing visible is left.</summary>
/// <param name="AsOf">The instant this scroll is pinned to; pass it to new-since so the pill counts from the same moment.</param>
public sealed record FeedPageDto(IReadOnlyList<FeedCardDto> Items, string? NextCursor, DateTime? AsOf = null);

/// <summary>
/// One polymorphic card; clients render by <see cref="PostType"/> and must tolerate kinds they do not know.
/// See Application/Feed/AGENTS.md §Cards for what each field may carry (funding: a percent, never an amount or a backer).
/// </summary>
/// <param name="SourceType">The table an envelope was projected from; null for a post a person wrote.</param>
/// <param name="Body">The card's main copy: the person's own words when <paramref name="BodyIsUserWritten"/>, else a system line.</param>
/// <param name="Task">A HELP_WANTED card's task facts; null on every other card.</param>
/// <param name="Subject">What the card is about; a card the projector has not touched yet reads as NOTE.</param>
/// <param name="State">The object's current state, only when the viewer may read the object; else null.</param>
/// <param name="Activity">Count and latest three events, only when the viewer may read the object; else empty.</param>
/// <param name="Detail">Per-kind facts the object's own page shows publicly, read from the re-read object; null when none.</param>
/// <param name="Tags">Labels for the hashtags the Tag table knows; unknown slugs are absent.</param>
/// <param name="Media">A note's images, only from a person's own post; null when none.</param>
/// <param name="Priority"><see cref="FeedPriority.Raised"/> while a significant transition is inside the boost window.</param>
public sealed record FeedCardDto(
    string Id,
    string PostType,
    string? SourceType,
    DateTime OccurredAt,
    FeedPersonDto Author,
    string? Title,
    string Body,
    bool BodyIsUserWritten,
    IReadOnlyList<string> Hashtags,
    FeedProjectSummaryDto? Project,
    FeedGuildSummaryDto? Guild,
    FeedLinkDto? Opportunity,
    FeedEventSummaryDto? Event,
    FeedFundingDto? Funding,
    FeedThreadDto? Thread,
    FeedCountersDto Counters,
    FeedViewerRelationDto Viewer,
    bool IsDiscovery,
    IReadOnlyList<FeedReasonDto> Reasons,
    FeedTaskDto? Task,
    FeedSubjectDto? Subject = null,
    FeedStateDto? State = null,
    FeedActivityDto? Activity = null,
    string Priority = FeedPriority.Normal,
    FeedDetailDto? Detail = null,
    IReadOnlyList<FeedTagDto>? Tags = null,
    IReadOnlyList<FeedMediaDto>? Media = null);

/// <summary>One image on a note: a public posts/ storage key (the client reads it through /api/media) and alt text.</summary>
public sealed record FeedMediaDto(string BucketPath, string? Alt);

/// <summary>
/// The reader's standing toward the card's subject, computed server-side; clients pick the primary action from
/// this, never from Reasons text. All false for a signed-out reader.
/// </summary>
/// <param name="IsMember">On the card's project team (creator or member) or in its guild (owner or member).</param>
/// <param name="IsFollowing">Follows the card's project or guild.</param>
/// <param name="CanClaim">A HELP_WANTED card whose task this viewer may pick up in one tap (TaskClaimRule.CanClaimInPlace); false otherwise.</param>
public sealed record FeedViewerRelationDto(bool IsMember, bool IsFollowing, bool CanClaim);

/// <summary>
/// The task a HELP_WANTED card asks for, shown only to a viewer who can see its project (Feed/AGENTS.md §Help wanted).
/// </summary>
/// <param name="State">OPEN (unassigned, not completed), PICKED_UP (assigned, not completed) or DONE (COMPLETED).</param>
/// <param name="AssigneeName">The assignee's display name once the task is picked up; null while OPEN.</param>
/// <param name="Paid">equityReward &gt; 0: the task page runs the payout readiness check, so the card never claims in place.</param>
/// <param name="AskedBy">Who asked for help (a folded ask); only when their profile is visible to the viewer.</param>
public sealed record FeedTaskDto(string Id, string State, string? AssigneeName, bool Paid, FeedAskerDto? AskedBy = null);

public sealed record FeedAskerDto(string Id, string Name);

public sealed record FeedPersonDto(string Id, string? Name, string? Image);

/// <summary>The card's project, as public as the card itself: no funding figures.</summary>
public sealed record FeedProjectSummaryDto(string Id, string Title, string Slug, string? Summary, IReadOnlyList<string> Sectors);

public sealed record FeedGuildSummaryDto(string Id, string Name, string Slug);

/// <summary>The card's opportunity; the opportunity page resolves by <paramref name="Slug"/>.</summary>
public sealed record FeedLinkDto(string Id, string Title, string Slug);

public sealed record FeedEventSummaryDto(string Id, string Title, DateTime StartsAt);

/// <summary>Aggregate progress only: the highest funding mark reached. Never an amount, never a backer.</summary>
public sealed record FeedFundingDto(int Percent);

/// <summary>Where a DISCUSSION card's conversation lives; replies go there, never onto the card.</summary>
public sealed record FeedThreadDto(
    string Source,
    string CommentId,
    string? TargetType,
    string? TargetId,
    string? OpportunityId);

/// <param name="Replies">Replies on the card; for a DISCUSSION card, the native thread's replies.</param>
public sealed record FeedCountersDto(int Likes, int Replies, int Shares);

/// <param name="Kind">Stable code (FeedReasonKind); <paramref name="Text"/> is the sentence to show.</param>
/// <param name="About">PROJECT, GUILD, PERSON, SECTOR or TAG when the reason names something.</param>
public sealed record FeedReasonDto(string Kind, string Text, string? About, string? AboutId);

/// <summary>The card's subject: <paramref name="Kind"/> is a FeedSubjectKind name (clients map an unknown one to a safe fallback).</summary>
public sealed record FeedSubjectDto(string Kind, string Id);

/// <summary>The object's state: a stable <paramref name="Code"/>, a ready <paramref name="Label"/>, and who moved it when (name only, if visible).</summary>
public sealed record FeedStateDto(string Code, string Label, DateTime ChangedAt, string? ActorName);

/// <param name="Count">Every recorded event on the card, not only the three in <paramref name="Latest"/>.</param>
/// <param name="Latest">Newest first, at most three.</param>
public sealed record FeedActivityDto(int Count, IReadOnlyList<FeedActivityItemDto> Latest);

/// <param name="ActorName">Omitted unless the actor's profile is visible to the viewer.</param>
/// <param name="Text">Words attached to the event (a share note); null when there are none.</param>
public sealed record FeedActivityItemDto(string Kind, string? State, string? ActorName, DateTime OccurredAt, string? Text);

/// <summary>Card priority codes.</summary>
public static class FeedPriority
{
    public const string Normal = "normal";
    public const string Raised = "raised";
}

/// <summary>How many cards were updated since the viewer's page was pinned; capped, never an exact total.</summary>
/// <param name="Count">At most <see cref="FeedNewSinceDto.Cap"/>.</param>
/// <param name="Capped">More than <see cref="FeedNewSinceDto.Cap"/> exist; show "99+".</param>
public sealed record FeedNewSinceDto(int Count, bool Capped)
{
    public const int Cap = 99;
}

/// <summary>A hashtag the Tag table knows: its label and kind (INDUSTRY, SKILL, ...).</summary>
public sealed record FeedTagDto(string Slug, string Label, string Kind);

/// <summary>
/// Per-kind detail, one object keyed by the card's subject kind; only fields the object's own page shows publicly.
/// Never a vote tally, a per-member amount or a private field. Money-like values are display strings.
/// </summary>
public sealed record FeedDetailDto(
    FeedProductDetailDto? Product = null,
    FeedProposalDetailDto? Proposal = null,
    FeedOpportunityDetailDto? Opportunity = null,
    FeedEventDetailDto? Event = null,
    FeedMemberDetailDto? Member = null,
    FeedProjectDetailDto? Project = null,
    FeedGuildDetailDto? Guild = null);

public sealed record FeedProductDetailDto(string PriceLabel, string? Category);

/// <param name="Outcome">PASSED, REJECTED, EXECUTED or EXPIRED once decided; null while open. No tallies.</param>
public sealed record FeedProposalDetailDto(DateTime? ClosesAt, string? Outcome);

/// <param name="Role">The project role the opening is for, if any.</param>
/// <param name="KeyRequirement">First line of the listed requirements, cut to 120 characters.</param>
public sealed record FeedOpportunityDetailDto(string? Role, string? KeyRequirement, string Status);

public sealed record FeedEventDetailDto(DateTime StartsAt, DateTime EndsAt, string? Location);

public sealed record FeedMemberDetailDto(string? Headline);

/// <param name="Problem">The project's problem statement, cut to 200 characters.</param>
/// <param name="Stage">The project's status (DRAFT, PUBLISHED, FUNDED, ...).</param>
public sealed record FeedProjectDetailDto(string Problem, string Stage);

/// <param name="Description">First line of the guild's description, cut to 140 characters; null when it has none.</param>
/// <param name="MemberCount">The guild page's own member count (Guild.membersCount).</param>
/// <param name="ProjectCount">The guild page's own project count (Guild.projectsCount).</param>
public sealed record FeedGuildDetailDto(string? Description, int MemberCount, int ProjectCount);

/// <summary>A listed object's feed post and what its card shows socially; absent from the page when the object has no readable post.</summary>
/// <param name="SubjectKind">A FeedSubjectKind name.</param>
/// <param name="PostId">The card's post: the id a like, reply or follow acts on.</param>
/// <param name="Project">The post's project, so Follow has a subject even where the list row names none.</param>
public sealed record FeedSocialDto(
    string SubjectKind,
    string SubjectId,
    string PostId,
    FeedCountersDto Counters,
    FeedViewerRelationDto Viewer,
    FeedActivityDto Activity,
    FeedProjectSummaryDto? Project,
    FeedGuildSummaryDto? Guild);

public sealed record FeedSocialPageDto(IReadOnlyList<FeedSocialDto> Items);
