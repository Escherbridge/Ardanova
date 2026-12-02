namespace ArdaNova.Application.Services.Interfaces;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Domain.Models.Entities;

/// <summary>The skill tree: search, drill-down, custom skills, admin merge and member matching.</summary>
public interface ISkillService
{
    /// <summary>
    /// Nodes matching <paramref name="query"/> in any tier, best first; or the children of <paramref name="parentSlug"/>;
    /// or, with neither, the categories.
    /// </summary>
    Task<Result<IReadOnlyList<SkillNodeDto>>> SearchAsync(string? query, string? parentSlug, int limit, CancellationToken ct = default);

    /// <summary>Adds a free-text skill, or returns the node it already is (same slug, alias, or a merged-away name).</summary>
    Task<Result<SkillNodeDto>> AddCustomAsync(string actorUserId, AddCustomSkillDto dto, CancellationToken ct = default);

    /// <summary>The node for a slug, or for a label (creating an UNREVIEWED one), following merges. Used by writers that attach skills.</summary>
    Task<Result<SkillNode>> ResolveAsync(string actorUserId, string? slug, string? label, CancellationToken ct = default);

    /// <summary>Folds <paramref name="fromSlug"/> into another node: its links move, it stops being offered.</summary>
    Task<Result<SkillNodeDto>> MergeAsync(string fromSlug, MergeSkillDto dto, CancellationToken ct = default);

    /// <summary>Marks a member-added skill as reviewed.</summary>
    Task<Result<SkillNodeDto>> PromoteAsync(string slug, CancellationToken ct = default);

    /// <summary>The ids of these skills plus everything beneath them, so asking for a specialty also finds its skills.</summary>
    Task<IReadOnlyList<string>> ExpandToIdsAsync(IEnumerable<string> slugs, CancellationToken ct = default);

    /// <summary>The slug of each node id, for readers that hold ids (a member's skills list).</summary>
    Task<IReadOnlyDictionary<string, string>> GetSlugsByIdAsync(IEnumerable<string> nodeIds, CancellationToken ct = default);

    /// <summary>Members listing at least one of the skills (or anything beneath them), most matches first.</summary>
    Task<Result<IReadOnlyList<SkillMemberMatchDto>>> MatchMembersAsync(IReadOnlyList<string> slugs, string? viewerUserId, int limit, CancellationToken ct = default);
}
