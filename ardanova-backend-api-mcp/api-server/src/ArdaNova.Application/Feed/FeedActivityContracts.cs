namespace ArdaNova.Application.Feed;

using System.Text.Json;
using System.Text.Json.Nodes;
using ArdaNova.Domain.Models.Enums;

/// <summary>The object a card is about: (subjectKind, subjectId), the identity the one-card-per-object rule keys on.</summary>
public readonly record struct FeedSubjectRef(FeedSubjectKind Kind, string Id)
{
    public override string ToString() => $"{Kind}:{Id}";
}

/// <summary>
/// One row of history folded into a card (<c>FeedActivity</c>). <see cref="SourceKey"/> is unique, so writing the
/// same event twice is a no-op; see Feed/AGENTS.md §S2.
/// </summary>
/// <param name="SetsState">The activity moves the card's <c>activityState</c> (a milestone does, a help request does not).</param>
/// <param name="GuardsState">A change of the card's OWN object (claimed, filled, ended): skipped when the card already shows that state.</param>
/// <param name="CreditAuthorId">When set, the card is re-credited to this person (finished work credits whoever did it).</param>
public sealed record FeedActivityWrite(
    FeedSubjectRef Subject,
    string Kind,
    string? State,
    bool SetsState,
    bool GuardsState,
    string? ActorId,
    DateTime OccurredAt,
    string SourceKey,
    string? CreditAuthorId = null);

/// <summary>What a card says about its object when it is first written.</summary>
/// <param name="Snapshot">A few facts a stranger could read on the object's page, without <c>state</c> (the store adds it).</param>
public sealed record FeedCardSubject(
    FeedSubjectRef Ref,
    string State,
    string Snapshot,
    DateTime LastActivityAt,
    IReadOnlyList<FeedActivityWrite> Activities);

/// <summary>What the rules say about a stored card of a subject: the state and snapshot it should show now.</summary>
/// <param name="TransitionAt">When the object reached <paramref name="State"/>, as far as its row says (the time of a later transition).</param>
/// <param name="FirstAt">The time the card's first activity carries when it is written in this state (an open task: when it was created).</param>
/// <param name="ActorId">The person behind the state, shown as who claimed / finished / filled it.</param>
public sealed record FeedCardFacts(
    FeedSubjectRef Ref,
    string State,
    string Snapshot,
    DateTime TransitionAt,
    DateTime FirstAt,
    string? ActorId,
    string? CreditAuthorId);

/// <summary>Everything the rules know about one source row's card, judged once per source per pass.</summary>
public sealed record FeedCardEvaluation(
    FeedEnvelope? Entry,
    PostVisibility? Retained,
    FeedEnvelopeTargets Targets,
    string[] Hashtags,
    FeedCardFacts? Facts);

public enum FeedActivityOutcome
{
    Applied,

    /// <summary>The sourceKey (or the card's own state) says this was already folded in.</summary>
    AlreadyApplied,

    /// <summary>The object has no card (yet): nothing to fold into.</summary>
    NoCard,

    /// <summary>The actor or the card was deleted between the read and the write.</summary>
    TargetGone,
}

/// <summary>The activity kinds the projector writes; the publish lane adds SHARED.</summary>
public static class FeedActivityKinds
{
    public const string State = "STATE";
    public const string Milestone = "MILESTONE";
    public const string Funding = "FUNDING";
    public const string MemberJoined = "MEMBER_JOINED";
    public const string ProjectAdded = "PROJECT_ADDED";
    public const string HelpRequested = "HELP_REQUESTED";
    public const string HelpWithdrawn = "HELP_WITHDRAWN";

    /// <summary>An operator retracted the card; the projector and the backfill leave it retracted until a later MODERATION_LIFTED.</summary>
    public const string Moderated = "MODERATED";
    public const string ModerationLifted = "MODERATION_LIFTED";
    public const string Updated = "UPDATED";
}

/// <summary>The state codes a card carries in <c>activityState</c>; the ranker maps them to labels.</summary>
public static class FeedStates
{
    public const string Published = "PUBLISHED";
    public const string MilestoneCompleted = "MILESTONE_COMPLETED";
    public const string MemberJoined = "MEMBER_JOINED";
    public const string Founded = "FOUNDED";
    public const string ProjectAdded = "PROJECT_ADDED";
    public const string Open = "OPEN";
    public const string Claimed = "CLAIMED";
    public const string InReview = "IN_REVIEW";
    public const string Completed = "COMPLETED";
    public const string Reopened = "REOPENED";
    public const string Filled = "FILLED";
    public const string Closed = "CLOSED";
    public const string Scheduled = "SCHEDULED";
    public const string Live = "LIVE";
    public const string Ended = "ENDED";
    public const string Opened = "OPENED";
    public const string Passed = "PASSED";
    public const string Rejected = "REJECTED";
    public const string Executed = "EXECUTED";
    public const string Expired = "EXPIRED";
    public const string Listed = "LISTED";
    public const string Unlisted = "UNLISTED";
    public const string Updated = "UPDATED";
    public const string Joined = "JOINED";

    /// <summary>Marks a person's help request that its task's card now carries: hidden from the feed, still the author's.</summary>
    public const string Absorbed = "ABSORBED";

    public static string Funding(int percent) => $"FUNDING_{percent}";

    /// <summary>The mark in a FUNDING_n state, else null.</summary>
    public static int? FundingPercent(string? state)
        => state is not null && state.StartsWith("FUNDING_", StringComparison.Ordinal)
            && int.TryParse(state.AsSpan(8), out var percent) ? percent : null;
}

/// <summary>Deterministic <c>FeedActivity.sourceKey</c>s: {SUBJECT}:{id}:{state}[:{discriminator}].</summary>
public static class FeedActivityKeys
{
    /// <summary>A change of the object's own state; the time keeps a second CLAIMED (after a reopen) a distinct row.</summary>
    public static string State(FeedSubjectRef subject, string state, DateTime occurredAt)
        => Child(subject, state, new DateTimeOffset(DateTime.SpecifyKind(occurredAt, DateTimeKind.Utc)).ToUnixTimeSeconds().ToString());

    public static string Child(FeedSubjectRef subject, string state, string? discriminator)
        => discriminator is null ? $"{subject.Kind}:{subject.Id}:{state}" : $"{subject.Kind}:{subject.Id}:{state}:{discriminator}";
}

/// <summary>The card snapshot and when it may bump; shared by the projector, its store and the backfill.</summary>
public static class FeedSnapshots
{
    /// <summary>The snapshot as stored: the rules' facts plus the card's current state.</summary>
    public static string WithState(string facts, string? state)
    {
        var node = JsonNode.Parse(facts) as JsonObject ?? new JsonObject();
        if (state is not null)
            node["state"] = state;
        return node.ToJsonString();
    }

    /// <summary>True when the stored snapshot already carries these facts; the state key is the store's, not the rules'.</summary>
    public static bool SameFacts(string? stored, string facts)
    {
        if (string.IsNullOrWhiteSpace(stored))
            return false;
        try
        {
            var left = JsonNode.Parse(stored) as JsonObject;
            var right = JsonNode.Parse(facts) as JsonObject;
            if (left is null || right is null)
                return false;
            left.Remove("state");
            right.Remove("state");
            return JsonNode.DeepEquals(left, right);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>The moderation rule: a card is held while its latest MODERATED is not followed by a later MODERATION_LIFTED.</summary>
public static class FeedModeration
{
    public static bool IsModerated(DateTime? lastModeratedAt, DateTime? lastLiftedAt)
        => lastModeratedAt is { } moderated && (lastLiftedAt is not { } lifted || lifted <= moderated);
}

/// <summary>When a folded event may advance a card's <c>lastActivityAt</c>.</summary>
public static class FeedBump
{
    /// <summary>The new lastActivityAt: the event's time once the cooldown has passed since the last bump, else unchanged. Never backwards.</summary>
    public static DateTime Next(DateTime lastActivityAt, DateTime occurredAt, TimeSpan cooldown)
        => occurredAt >= lastActivityAt + cooldown ? occurredAt : lastActivityAt;
}
