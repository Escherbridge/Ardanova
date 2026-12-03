namespace ArdaNova.Application.Feed;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Domain.Models.Enums;
using Microsoft.EntityFrameworkCore;

/// <param name="SubjectKind">A FeedSubjectKind name other than NOTE or MEMBER.</param>
/// <param name="SubjectIds">The page's object ids (at most <see cref="FeedService.MaxSocialSubjects"/>).</param>
public sealed record FeedSocialRequest(string? ViewerId, string? SubjectKind, IReadOnlyCollection<string> SubjectIds);

/// <summary>List-row social read: see Feed/AGENTS.md section List rows.</summary>
public sealed partial class FeedService
{
    /// <summary>The largest page any list page asks for.</summary>
    public const int MaxSocialSubjects = 50;

    private const int MaxSocialIdLength = 100;

    private static readonly HashSet<string> SocialKinds = Enum.GetNames<FeedSubjectKind>()
        .Where(name => name is not nameof(FeedSubjectKind.NOTE) and not nameof(FeedSubjectKind.MEMBER))
        .ToHashSet(StringComparer.Ordinal);

    /// <inheritdoc/>
    public async Task<Result<FeedSocialPageDto>> GetSocialAsync(FeedSocialRequest request, CancellationToken ct = default)
    {
        // Exact names only: Enum.TryParse would accept "4".
        if (request.SubjectKind is null || !SocialKinds.Contains(request.SubjectKind))
            return Result<FeedSocialPageDto>.ValidationError("Unknown subject kind; use PROJECT, GUILD, EVENT, OPPORTUNITY, PROPOSAL, TASK or PRODUCT");
        var kind = Enum.Parse<FeedSubjectKind>(request.SubjectKind);

        var wanted = request.SubjectIds.Distinct(StringComparer.Ordinal).ToArray();
        if (wanted.Length > MaxSocialSubjects)
            return Result<FeedSocialPageDto>.ValidationError($"Ask for at most {MaxSocialSubjects} objects at a time");
        if (wanted.Any(id => id.Length is 0 or > MaxSocialIdLength || !id.All(IsSocialIdChar)))
            return Result<FeedSocialPageDto>.ValidationError("An object id is malformed");
        if (wanted.Length == 0)
            return Result<FeedSocialPageDto>.Success(new FeedSocialPageDto([]));

        var viewerId = string.IsNullOrWhiteSpace(request.ViewerId) ? null : request.ViewerId;

        // The stream's one gate, then its "still servable" re-check, so an unreadable or vanished object reads as no object.
        var found = await HydrationRowsOf(ReadableCards(viewerId)
                .Where(post => post.subjectKind == kind && post.subjectId != null && wanted.Contains(post.subjectId)))
            .ToListAsync(ct);
        var (_, _, live, _) = await ServableAsync(found, ct);

        // An object's oldest card is its canonical one (the order the publish lane looks it up in).
        var rows = live
            .GroupBy(row => row.SubjectId!, StringComparer.Ordinal)
            .Select(group => group.OrderBy(row => row.CreatedAt).ThenBy(row => row.Id, StringComparer.Ordinal).First())
            .ToList();

        // No early return when nothing is readable: the same reads run, so latency does not tell a hidden object from a visible one.
        var viewer = viewerId is null
            ? FeedViewer.Anonymous
            : ViewerFrom(viewerId, await _reads.ReadViewerAsync(viewerId, ct), FeedTopicCanon.Build([]));
        var objectReadable = await ReadableObjectsAsync(viewerId, rows, ct);
        var activity = await ActivityAsync(objectReadable, ct);
        var names = await _reads.ReadNamesAsync(new FeedNameRequest(
            rows.Select(row => row.ProjectId).OfType<string>().ToHashSet(),
            rows.Select(row => row.GuildId).OfType<string>().ToHashSet(),
            [], [], []), ct);

        var items = rows.Select(row => new FeedSocialDto(
            kind.ToString(),
            row.SubjectId!,
            row.Id,
            new FeedCountersDto(row.Likes, row.Comments, row.Shares),
            RelationOf(viewer, row.AuthorId, row.ProjectId, row.GuildId, task: null),
            objectReadable.Contains(row.Id) ? ActivityOf(row, activity.GetValueOrDefault(row.Id), viewerId) : new FeedActivityDto(0, []),
            row.ProjectId is { } projectId && names.Projects.TryGetValue(projectId, out var project)
                ? new FeedProjectSummaryDto(project.Id, project.Title, project.Slug, project.Summary, project.Sectors)
                : null,
            row.GuildId is { } guildId && names.Guilds.TryGetValue(guildId, out var guild)
                ? new FeedGuildSummaryDto(guild.Id, guild.Name, guild.Slug)
                : null)).ToList();
        return Result<FeedSocialPageDto>.Success(new FeedSocialPageDto(items));
    }

    private static bool IsSocialIdChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
}
