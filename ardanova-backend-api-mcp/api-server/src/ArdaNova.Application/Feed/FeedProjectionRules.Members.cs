namespace ArdaNova.Application.Feed;

using System.Text.Json;
using ArdaNova.Domain.Models.Enums;

/// <summary>The automatic "joined ArdaNova" card; see Feed/AGENTS.md §S2 Members.</summary>
public static partial class FeedProjectionRules
{
    /// <summary>The longest headline a card carries.</summary>
    public const int HeadlineLength = 120;

    /// <summary>
    /// PostVisibility has no "signed-in members" value (a new value is a Postgres enum migration), so the card is
    /// PUBLIC and the read gate itself hides MEMBER cards from a viewer with no identity
    /// (<c>PostVisibilityPolicy</c>); every signed-in viewer reads it.
    /// </summary>
    public const PostVisibility MemberCardAudience = PostVisibility.PUBLIC;

    /// <summary>
    /// A person earns a "joined" card once their sign-up is complete: a verified email (stamped when sign-in finishes -
    /// Google sign-in at account creation, email sign-in when the link is used) and a display name to show. The schema
    /// has no deactivation or profile-visibility flag, so withdrawing either one is what takes the card back.
    /// </summary>
    public static bool IsEligibleMember(MemberSource member)
        => member.EmailVerified is not null && !string.IsNullOrWhiteSpace(member.Name);

    private static FeedEnvelope? EnterMember(MemberSource member)
        => IsEligibleMember(member) && MemberFacts(member) is { } facts
            ? SubjectEnvelope(PostType.MEMBER_JOINED, member, MemberCardAudience, member.Id, member.CreatedAt,
                member.Name!.Trim(), FeedEnvelopeCopy.MemberJoined, facts)
            : null;

    private static PostVisibility? RetainMember(MemberSource member) => IsEligibleMember(member) ? MemberCardAudience : null;

    private static FeedCardFacts? MemberFacts(MemberSource member)
        => new(
            member.Ref,
            FeedStates.Joined,
            // Public profile fields only: never the email, phone, links or anything private.
            JsonSerializer.Serialize(new
            {
                name = member.Name?.Trim(),
                image = member.Image,
                headline = HeadlineOf(member.Bio),
            }),
            member.CreatedAt, member.CreatedAt, member.Id, null);

    /// <summary>A profile has no headline column; the first line of the bio stands in, cut to <see cref="HeadlineLength"/>.</summary>
    public static string? HeadlineOf(string? bio)
    {
        var line = bio?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(line))
            return null;
        return line.Length <= HeadlineLength ? line : line[..(HeadlineLength - 1)].TrimEnd() + "…";
    }
}
