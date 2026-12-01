namespace ArdaNova.Application.Feed;

using ArdaNova.Domain.Models.Enums;
using Microsoft.Extensions.Configuration;

/// <summary>One publish: a new note, or an object's single card. See Feed/AGENTS.md §S3 publish.</summary>
/// <param name="SubjectKind">NOTE writes a new post; MEMBER is the author's own introduction; every other kind is an object.</param>
/// <param name="SubjectId">The object's id; omitted for a NOTE and for MEMBER (always the author).</param>
/// <param name="Content">A note's text, or the words the author adds to the object's card.</param>
/// <param name="Visibility">May only NARROW the audience the object's own visibility allows; never widens it.</param>
/// <param name="Ask">TASK only: mark the task card as asking for help.</param>
/// <param name="ProjectId">NOTE only: attach the note to a project the author belongs to.</param>
/// <param name="GuildId">NOTE only: attach the note to a guild the author belongs to.</param>
public sealed record FeedPublishRequest(
    FeedSubjectKind SubjectKind,
    string? SubjectId = null,
    string? Content = null,
    PostVisibility? Visibility = null,
    bool? Ask = null,
    string? ProjectId = null,
    string? GuildId = null);

/// <summary>What a publish did to the card.</summary>
public enum FeedPublishOutcome
{
    Created,
    Restored,
    Updated,
    /// <summary>An identical repeat inside the cooldown, or an ask already marked: nothing was written.</summary>
    Unchanged,
}

/// <summary>The publish answer: the card, what happened to it, and the audience it actually has.</summary>
public sealed record FeedPublishResponse(
    string CardId,
    string Outcome,
    string SubjectKind,
    string? SubjectId,
    string Audience);

public enum FeedPublishStatus
{
    Ok,
    /// <summary>400: the request itself is malformed.</summary>
    Invalid,
    /// <summary>401: no signed author.</summary>
    Unauthorized,
    /// <summary>404: no such object, or one the caller cannot see (never revealed).</summary>
    NotFound,
    /// <summary>403: the caller can see the object but is not its creator, owner or a member of its project or guild.</summary>
    Forbidden,
    /// <summary>422: the object cannot have a card right now (a draft, closed, invite-only, retracted by a moderator).</summary>
    NotEligible,
    /// <summary>429: the author published too often; <see cref="FeedPublishResult.RetryAfterSeconds"/> says when to retry.</summary>
    RateLimited,
}

/// <summary>A publish result with its own 429 (the shared Result type has none).</summary>
public sealed record FeedPublishResult(
    FeedPublishStatus Status,
    FeedPublishResponse? Value = null,
    string? Error = null,
    int? RetryAfterSeconds = null)
{
    public bool IsSuccess => Status == FeedPublishStatus.Ok;

    public static FeedPublishResult Success(FeedPublishResponse value) => new(FeedPublishStatus.Ok, value);

    public static FeedPublishResult Fail(FeedPublishStatus status, string error) => new(status, Error: error);
}

/// <summary>The outcome of an operator's retraction.</summary>
public sealed record FeedRetractResult(FeedPublishStatus Status, string? Error = null, bool AlreadyRetracted = false)
{
    public bool IsSuccess => Status == FeedPublishStatus.Ok;
}

public interface IFeedPublishService
{
    /// <summary>Publishes for <paramref name="authorId"/>, the signed actor (never a request value).</summary>
    Task<FeedPublishResult> PublishAsync(string authorId, FeedPublishRequest request, CancellationToken ct = default);

    /// <summary>Moderation: hides a card from every read. The reason is required and is recorded on the card as a MODERATED activity.</summary>
    Task<FeedRetractResult> RetractAsync(string cardId, string operatorId, string reason, CancellationToken ct = default);

    /// <summary>Lifts a moderation: writes MODERATION_LIFTED later than the last MODERATED; the card is restored by the projector's next cycle or the author's re-publish.</summary>
    Task<FeedRetractResult> UnretractAsync(string cardId, string operatorId, string reason, CancellationToken ct = default);
}

/// <summary>A transaction-scoped advisory lock on a text key, so check-then-act on one author or one subject is serial.</summary>
public interface IFeedPublishLock
{
    /// <summary>Waits for the lock; it is released when the open transaction ends.</summary>
    Task AcquireAsync(string key, CancellationToken ct);

    /// <summary>The projector's own per-subject lock (FeedEnvelopeStore.LockSubjectAsync): one key, so one card per object.</summary>
    Task AcquireSubjectAsync(FeedSubjectRef subject, CancellationToken ct);
}

/// <summary>Publish limits, from <c>Feed:PublishPerHour</c> (20) and <c>Feed:BumpCooldown</c> (06:00:00).</summary>
public sealed record FeedPublishOptions(int PublishPerHour, TimeSpan BumpCooldown)
{
    public const int DefaultPublishPerHour = 20;
    public static readonly TimeSpan DefaultBumpCooldown = TimeSpan.FromHours(6);

    public static FeedPublishOptions Default { get; } = new(DefaultPublishPerHour, DefaultBumpCooldown);

    /// <summary>A missing or malformed value falls back to its default; a non-positive limit is malformed.</summary>
    public static FeedPublishOptions FromConfiguration(IConfiguration? configuration)
    {
        var perHour = int.TryParse(configuration?["Feed:PublishPerHour"], System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var parsedLimit) && parsedLimit > 0
            ? parsedLimit
            : DefaultPublishPerHour;
        var cooldown = TimeSpan.TryParse(configuration?["Feed:BumpCooldown"],
            System.Globalization.CultureInfo.InvariantCulture, out var parsedSpan) && parsedSpan >= TimeSpan.Zero
            ? parsedSpan
            : DefaultBumpCooldown;
        return new(perHour, cooldown);
    }
}

/// <summary>Where an activity's words live: <c>FeedActivity.text</c>, or <c>state</c> on rows written before that column existed.</summary>
public static class FeedActivityText
{
    /// <summary>The words of a SHARED / INTRODUCED / MODERATED activity; null for every other kind (their <c>state</c> is a code, never words).</summary>
    public static string? Of(string kind, string? text, string? state)
        => text ?? (kind is FeedPublishService.SharedKind or FeedPublishService.IntroducedKind ? state : null);
}

/// <summary>The introduce-yourself prompt: shown until the member writes something or dismisses it.</summary>
public interface IFeedIntroService
{
    /// <summary>True only when the member has no written post, no introduction, and has not dismissed the prompt.</summary>
    Task<bool> ShowAsync(string userId, CancellationToken ct = default);

    /// <summary>Records the dismissal once; a second call changes nothing.</summary>
    Task DismissAsync(string userId, CancellationToken ct = default);
}

/// <summary>"A person wrote this row": the negation of the one system-card predicate, so the two can never drift.</summary>
public static class FeedPostOrigin
{
    public static readonly System.Linq.Expressions.Expression<Func<ArdaNova.Domain.Models.Entities.Post, bool>> WrittenByAPerson =
        System.Linq.Expressions.Expression.Lambda<Func<ArdaNova.Domain.Models.Entities.Post, bool>>(
            System.Linq.Expressions.Expression.Not(FeedProjectionRules.IsProjectorCard.Body),
            FeedProjectionRules.IsProjectorCard.Parameters);
}
