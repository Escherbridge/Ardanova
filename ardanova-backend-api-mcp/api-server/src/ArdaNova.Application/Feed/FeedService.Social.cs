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
    public const int MaxSocialSubjects = 100;

    /// <inheritdoc/>
    public async Task<Result<FeedSocialPageDto>> GetSocialAsync(FeedSocialRequest request, CancellationToken ct = default)
    {
        if (!Enum.TryParse<FeedSubjectKind>(request.SubjectKind, ignoreCase: true, out var kind)
            || kind is FeedSubjectKind.NOTE or FeedSubjectKind.MEMBER)
            return Result<FeedSocialPageDto>.ValidationError("Unknown subject kind; use PROJECT, GUILD, EVENT, OPPORTUNITY, PROPOSAL, TASK or PRODUCT");

        var wanted = request.SubjectIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        if (wanted.Length > MaxSocialSubjects)
            return Result<FeedSocialPageDto>.ValidationError($"Ask for at most {MaxSocialSubjects} objects at a time");
        if (wanted.Length == 0)
            return Result<FeedSocialPageDto>.Success(new FeedSocialPageDto([]));

        var viewerId = string.IsNullOrWhiteSpace(request.ViewerId) ? null : request.ViewerId;

        // Query 1: the cards, through the same gate the stream reads (audience, draft project, retraction, moderation).
        var found = await OnAReadableSubject(_posts.Query().AsNoTracking().ReadableBy(viewerId), viewerId)
            .Where(post => post.subjectKind == kind && post.subjectId != null && wanted.Contains(post.subjectId))
            .Select(post => new HydrationRow
            {
                Id = post.id,
                AuthorId = post.authorId,
                ProjectId = post.projectId,
                GuildId = post.guildId,
                Likes = post.likesCount,
                Comments = post.commentsCount,
                Shares = post.sharesCount,
                CreatedAt = post.createdAt,
                SubjectKind = post.subjectKind,
                SubjectId = post.subjectId,
                ActivityCount = post.activityCount,
            })
            .ToListAsync(ct);

        // An object's oldest card is its canonical one (the order the publish lane looks it up in).
        var rows = found
            .GroupBy(row => row.SubjectId!, StringComparer.Ordinal)
            .Select(group => group.OrderBy(row => row.CreatedAt).ThenBy(row => row.Id, StringComparer.Ordinal).First())
            .ToList();
        if (rows.Count == 0)
            return Result<FeedSocialPageDto>.Success(new FeedSocialPageDto([]));

        // Then one batch each for the whole page: viewer follows, subject projects, visible projects, activity, names.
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
}
