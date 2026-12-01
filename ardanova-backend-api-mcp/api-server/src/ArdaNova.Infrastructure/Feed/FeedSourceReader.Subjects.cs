namespace ArdaNova.Infrastructure.Feed;

using ArdaNova.Application.Feed;
using System.Linq.Expressions;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using Microsoft.EntityFrameworkCore;

/// <summary>The subject-only kinds (member, proposal, product); see Application/Feed/AGENTS.md §S2.</summary>
public sealed partial class FeedSourceReader
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<FeedSubjectSource>> ReadSubjectsChangedSinceAsync(
        FeedSubjectKind kind,
        DateTime? since,
        CancellationToken ct = default)
        => await ReadSubjectsAsync(kind, new Scope(since, null), ct);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<FeedSubjectSource>> ReadSubjectsByIdsAsync(
        FeedSubjectKind kind,
        IReadOnlyCollection<string> ids,
        CancellationToken ct = default)
        => ids.Count == 0 ? [] : await ReadSubjectsAsync(kind, new Scope(null, ids.ToArray()), ct);

    private async Task<List<FeedSubjectSource>> ReadSubjectsAsync(FeedSubjectKind kind, Scope scope, CancellationToken ct)
    {
        var ids = scope.Ids ?? [];
        var since = scope.Since ?? DateTime.MinValue;
        List<FeedSubjectSource> rows = kind switch
        {
            // Only public profile fields leave the user row: name, avatar, bio. Never the email or anything private.
            FeedSubjectKind.MEMBER => await ReadRows<User, FeedSubjectSource>(
                Within(_context.Users, scope, u => ids.Contains(u.id),
                    u => u.createdAt >= since || u.updatedAt >= since || u.emailVerified >= since),
                u => new MemberSource(u.id, u.name, u.image, u.bio, u.emailVerified, u.createdAt, u.updatedAt), ct),

            FeedSubjectKind.PROPOSAL => await ReadRows<Proposal, FeedSubjectSource>(
                Within(_context.Proposals, scope, p => ids.Contains(p.id), p => p.updatedAt >= since || p.Project!.updatedAt >= since),
                p => new ProposalSource(p.id, p.projectId, p.creatorId, p.title, p.type, p.status, p.quorum,
                    p.threshold, p.createdAt, p.updatedAt, p.votingStart, p.Project!.status,
                    p.Project.status != ProjectStatus.DRAFT && p.Project.publishedAt != null)
                {
                    Copy = p.title + "\n" + p.description,
                }, ct),

            FeedSubjectKind.PRODUCT => await ReadRows<Product, FeedSubjectSource>(
                Within(_context.Products, scope, p => ids.Contains(p.id), p => p.updatedAt >= since || p.Project!.updatedAt >= since),
                p => new ProductSource(p.id, p.projectId, p.userId, p.name, p.price, p.category, p.isActive,
                    p.createdAt, p.updatedAt, p.Project!.status,
                    p.Project.status != ProjectStatus.DRAFT && p.Project.publishedAt != null)
                {
                    Copy = p.name + "\n" + (p.description ?? ""),
                }, ct),

            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No feed source reader for this subject kind."),
        };

        return rows;
    }

    private static async Task<List<TSource>> ReadRows<TEntity, TSource>(
        IQueryable<TEntity> rows,
        Expression<Func<TEntity, TSource>> projection,
        CancellationToken ct)
        where TEntity : class
        where TSource : class
        => await rows.AsNoTracking().Select(projection).ToListAsync(ct);
}
