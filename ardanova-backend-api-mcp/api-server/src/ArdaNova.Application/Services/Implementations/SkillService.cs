namespace ArdaNova.Application.Services.Implementations;

using System.Data.Common;
using System.Linq.Expressions;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Settings;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using Microsoft.EntityFrameworkCore;

/// <summary>The three-tier skill tree and member-added skills. See Services/Implementations/AGENTS.md §Skills.</summary>
public class SkillService : ISkillService
{
    public const int DefaultLimit = 30;
    public const int MaxLimit = 100;
    public const int MaxRequestedSkills = 20;
    /// <summary>How many new custom skills one member may add per day; a spam brake, far above honest use.</summary>
    public const int CustomSkillsPerDay = 20;

    private const int MaxMergeHops = 5;

    private readonly IRepository<SkillNode> _nodes;
    private readonly IRepository<UserSkill> _userSkills;
    private readonly IRepository<OpportunitySkill> _opportunitySkills;
    private readonly IRepository<User> _users;
    private readonly IUnitOfWork _unitOfWork;
    private readonly DirectoryOptions _directory;

    public SkillService(
        IRepository<SkillNode> nodes,
        IRepository<UserSkill> userSkills,
        IRepository<OpportunitySkill> opportunitySkills,
        IRepository<User> users,
        IUnitOfWork unitOfWork,
        DirectoryOptions directory)
    {
        _nodes = nodes;
        _userSkills = userSkills;
        _opportunitySkills = opportunitySkills;
        _users = users;
        _unitOfWork = unitOfWork;
        _directory = directory;
    }

    /// <summary>What a search reads per node; parents are joined in the projection so the path needs no second query.</summary>
    private sealed class NodeRow
    {
        public string Slug { get; init; } = null!;
        public string Label { get; init; } = null!;
        public SkillTier Tier { get; init; }
        public SkillStatus Status { get; init; }
        public int SortOrder { get; init; }
        public string? Aliases { get; init; }
        public string? ParentSlug { get; init; }
        public string? ParentLabel { get; init; }
        public string? GrandparentLabel { get; init; }
    }

    private static readonly Expression<Func<SkillNode, NodeRow>> NodeRowOf = n => new NodeRow
    {
        Slug = n.slug,
        Label = n.label,
        Tier = n.tier,
        Status = n.status,
        SortOrder = n.sortOrder,
        Aliases = n.aliases,
        ParentSlug = n.Parent != null ? n.Parent.slug : null,
        ParentLabel = n.Parent != null ? n.Parent.label : null,
        GrandparentLabel = n.Parent != null && n.Parent.Parent != null ? n.Parent.Parent.label : null,
    };

    public async Task<Result<IReadOnlyList<SkillNodeDto>>> SearchAsync(
        string? query, string? parentSlug, int limit, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit <= 0 ? DefaultLimit : limit, 1, MaxLimit);
        var text = (query ?? string.Empty).Trim();

        IReadOnlyList<NodeRow> rows;
        if (!string.IsNullOrWhiteSpace(parentSlug))
        {
            var parent = await _nodes.FindOneAsync(n => n.slug == parentSlug && n.isActive && n.status != SkillStatus.MERGED, ct);
            if (parent is null)
                return Result<IReadOnlyList<SkillNodeDto>>.NotFound($"Skill '{parentSlug}' not found");
            var parentId = parent.id;
            rows = await _nodes.FindProjectedAsync(
                n => n.parentId == parentId && n.isActive && n.status != SkillStatus.MERGED, NodeRowOf, ct);
        }
        else if (text.Length == 0)
        {
            rows = await _nodes.FindProjectedAsync(
                n => n.tier == SkillTier.CATEGORY && n.isActive && n.status != SkillStatus.MERGED, NodeRowOf, ct);
        }
        else
        {
            var lowered = text.ToLowerInvariant();
            var slugText = SkillSlug.From(text);
            rows = await _nodes.FindProjectedAsync(
                n => n.isActive && n.status != SkillStatus.MERGED
                     && (n.label.ToLower().Contains(lowered)
                         || (slugText != "" && n.slug.Contains(slugText))
                         || (n.aliases != null && n.aliases.Contains(lowered))),
                NodeRowOf, ct);
        }

        var lowerText = text.ToLowerInvariant();
        var ranked = rows
            .OrderBy(row => Rank(row, lowerText))
            .ThenByDescending(row => row.Tier)
            .ThenBy(row => row.SortOrder)
            .ThenBy(row => row.Label, StringComparer.Ordinal)
            .Take(limit)
            .Select(row => ToDto(row, created: false))
            .ToList();
        return Result<IReadOnlyList<SkillNodeDto>>.Success(ranked);
    }

    /// <summary>0 exact label, 1 label prefix, 2 a word starts with it, 3 alias hit, 4 anything else that matched.</summary>
    private static int Rank(NodeRow row, string text)
    {
        if (text.Length == 0)
            return 0;
        var label = row.Label.ToLowerInvariant();
        if (label == text)
            return 0;
        if (label.StartsWith(text, StringComparison.Ordinal))
            return 1;
        if (label.Split(' ', '-', '/', '(').Any(word => word.StartsWith(text, StringComparison.Ordinal)))
            return 2;
        return row.Aliases is not null && row.Aliases.Split(',').Any(alias => alias.StartsWith(text, StringComparison.Ordinal)) ? 3 : 4;
    }

    public async Task<Result<SkillNodeDto>> AddCustomAsync(string actorUserId, AddCustomSkillDto dto, CancellationToken ct = default)
    {
        var made = await FindOrCreateAsync(actorUserId, dto.Label, dto.ParentSlug, ct);
        if (!made.IsSuccess)
            return Result<SkillNodeDto>.ValidationError(made.Error ?? "Could not add the skill");
        return Result<SkillNodeDto>.Success(await ToDtoAsync(made.Value!.Node, made.Value.Created, ct));
    }

    public async Task<Result<SkillNode>> ResolveAsync(string actorUserId, string? slug, string? label, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(slug))
        {
            var found = await _nodes.FindOneAsync(n => n.slug == slug && n.isActive, ct);
            if (found is null)
                return Result<SkillNode>.ValidationError($"Unknown skill '{slug}'.");
            return Result<SkillNode>.Success(await FollowMergeAsync(found, ct));
        }

        var made = await FindOrCreateAsync(actorUserId, label, parentSlug: null, ct);
        return made.IsSuccess
            ? Result<SkillNode>.Success(made.Value!.Node)
            : Result<SkillNode>.ValidationError(made.Error ?? "Could not add the skill");
    }

    private sealed record Made(SkillNode Node, bool Created);

    private async Task<Result<Made>> FindOrCreateAsync(string actorUserId, string? rawLabel, string? parentSlug, CancellationToken ct)
    {
        var label = SkillSlug.CleanLabel(rawLabel);
        var slug = SkillSlug.From(label);
        if (slug.Length == 0)
            return Result<Made>.ValidationError("A skill name needs at least one letter or digit.");
        if (label.Length > SkillSlug.MaxLabelLength)
            return Result<Made>.ValidationError($"A skill name must be {SkillSlug.MaxLabelLength} characters or fewer.");

        SkillNode? parent = null;
        if (!string.IsNullOrWhiteSpace(parentSlug))
        {
            parent = await _nodes.FindOneAsync(n => n.slug == parentSlug && n.isActive && n.status != SkillStatus.MERGED, ct);
            if (parent is null || parent.tier != SkillTier.SPECIALTY)
                return Result<Made>.ValidationError("File a new skill under a specialty, or leave the specialty empty.");
        }

        var existing = await FindExistingAsync(slug, label, ct);
        if (existing is not null)
            return Result<Made>.Success(new Made(existing, Created: false));

        var since = DateTime.UtcNow.AddDays(-1);
        var recent = await _nodes.CountAsync(
            n => n.createdByUserId == actorUserId && n.status == SkillStatus.UNREVIEWED && n.createdAt > since, ct);
        if (recent >= CustomSkillsPerDay)
            return Result<Made>.ValidationError("You have added many new skills today. Try again tomorrow, or pick an existing one.");

        var now = DateTime.UtcNow;
        var node = new SkillNode
        {
            id = "skill_" + slug,
            slug = slug,
            label = label,
            tier = SkillTier.SKILL,
            parentId = parent?.id,
            sortOrder = 0,
            status = SkillStatus.UNREVIEWED,
            createdByUserId = actorUserId,
            isActive = true,
            createdAt = now,
            updatedAt = now,
        };
        await _nodes.AddAsync(node, ct);
        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateException failure) when (failure.InnerException is DbException { SqlState: "23505" })
        {
            // Two members typed the same new skill at once: the other insert won; use theirs.
            _unitOfWork.ClearTrackedChanges();
            var winner = await FindExistingAsync(slug, label, ct);
            if (winner is null)
                throw;
            return Result<Made>.Success(new Made(winner, Created: false));
        }

        return Result<Made>.Success(new Made(node, Created: true));
    }

    /// <summary>The node a typed label already is: same slug, else a curated node listing it as an alias; merged nodes lead to their target.</summary>
    private async Task<SkillNode?> FindExistingAsync(string slug, string label, CancellationToken ct)
    {
        var bySlug = await _nodes.FindOneAsync(n => n.slug == slug, ct);
        if (bySlug is not null)
            return await FollowMergeAsync(bySlug, ct);

        var wrapped = "," + label.ToLowerInvariant() + ",";
        return await _nodes.FindOneAsync(
            n => n.status == SkillStatus.CURATED && n.isActive && n.aliases != null && ("," + n.aliases + ",").Contains(wrapped), ct);
    }

    private async Task<SkillNode> FollowMergeAsync(SkillNode node, CancellationToken ct)
    {
        for (var hop = 0; hop < MaxMergeHops && node.status == SkillStatus.MERGED && node.mergedIntoId is { } targetId; hop++)
        {
            var target = await _nodes.GetByIdAsync(targetId, ct);
            if (target is null)
                break;
            node = target;
        }

        return node;
    }

    public async Task<Result<SkillNodeDto>> MergeAsync(string fromSlug, MergeSkillDto dto, CancellationToken ct = default)
    {
        var from = await _nodes.FindOneAsync(n => n.slug == fromSlug, ct);
        if (from is null)
            return Result<SkillNodeDto>.NotFound($"Skill '{fromSlug}' not found");
        var into = await _nodes.FindOneAsync(n => n.slug == dto.IntoSlug, ct);
        if (into is null)
            return Result<SkillNodeDto>.NotFound($"Skill '{dto.IntoSlug}' not found");

        into = await FollowMergeAsync(into, ct);
        if (from.tier != SkillTier.SKILL || into.tier != SkillTier.SKILL)
            return Result<SkillNodeDto>.ValidationError("Only skills can be merged, not categories or specialties.");
        if (from.id == into.id)
            return Result<SkillNodeDto>.ValidationError("A skill cannot be merged into itself.");

        var fromId = from.id;
        var intoId = into.id;

        var memberRows = await _userSkills.FindAsync(row => row.skillNodeId == fromId || row.skillNodeId == intoId, ct);
        foreach (var row in memberRows.Where(row => row.skillNodeId == fromId))
        {
            var survivor = memberRows.FirstOrDefault(other => other.userId == row.userId && other.skillNodeId == intoId);
            if (survivor is null)
            {
                row.skillNodeId = intoId;
                await _userSkills.UpdateAsync(row, ct);
            }
            else
            {
                survivor.level = Math.Max(survivor.level, row.level);
                await _userSkills.UpdateAsync(survivor, ct);
                await _userSkills.DeleteAsync(row, ct);
            }
        }

        var opportunityRows = await _opportunitySkills.FindAsync(row => row.skillNodeId == fromId || row.skillNodeId == intoId, ct);
        foreach (var row in opportunityRows.Where(row => row.skillNodeId == fromId))
        {
            if (opportunityRows.Any(other => other.opportunityId == row.opportunityId && other.skillNodeId == intoId))
            {
                await _opportunitySkills.DeleteAsync(row, ct);
            }
            else
            {
                row.skillNodeId = intoId;
                await _opportunitySkills.UpdateAsync(row, ct);
            }
        }

        // Earlier merges that pointed at this node now point at the final target, so a lookup is one hop.
        foreach (var earlier in await _nodes.FindAsync(n => n.mergedIntoId == fromId, ct))
        {
            earlier.mergedIntoId = intoId;
            await _nodes.UpdateAsync(earlier, ct);
        }

        from.status = SkillStatus.MERGED;
        from.mergedIntoId = intoId;
        from.updatedAt = DateTime.UtcNow;
        await _nodes.UpdateAsync(from, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return Result<SkillNodeDto>.Success(await ToDtoAsync(into, created: false, ct));
    }

    public async Task<Result<SkillNodeDto>> PromoteAsync(string slug, CancellationToken ct = default)
    {
        var node = await _nodes.FindOneAsync(n => n.slug == slug, ct);
        if (node is null)
            return Result<SkillNodeDto>.NotFound($"Skill '{slug}' not found");
        if (node.status == SkillStatus.MERGED)
            return Result<SkillNodeDto>.ValidationError("A merged skill cannot be promoted.");

        node.status = SkillStatus.CURATED;
        node.updatedAt = DateTime.UtcNow;
        await _nodes.UpdateAsync(node, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return Result<SkillNodeDto>.Success(await ToDtoAsync(node, created: false, ct));
    }

    public async Task<IReadOnlyDictionary<string, string>> GetSlugsByIdAsync(IEnumerable<string> nodeIds, CancellationToken ct = default)
    {
        var wanted = nodeIds.Distinct().ToList();
        if (wanted.Count == 0)
            return new Dictionary<string, string>();
        var rows = await _nodes.FindProjectedAsync(n => wanted.Contains(n.id), n => new { n.id, n.slug }, ct);
        return rows.ToDictionary(row => row.id, row => row.slug);
    }

    public async Task<IReadOnlyList<string>> ExpandToIdsAsync(IEnumerable<string> slugs, CancellationToken ct = default)
    {
        var wanted = slugs.Where(slug => !string.IsNullOrWhiteSpace(slug)).Distinct().Take(MaxRequestedSkills).ToList();
        if (wanted.Count == 0)
            return [];

        var roots = await _nodes.FindProjectedAsync(n => wanted.Contains(n.slug), n => new { n.id, n.mergedIntoId }, ct);
        var ids = new HashSet<string>(roots.Select(root => root.id).Concat(roots.Where(r => r.mergedIntoId != null).Select(r => r.mergedIntoId!)));

        // Three tiers: two child hops reach everything beneath a category.
        var frontier = ids.ToList();
        for (var depth = 0; depth < 2 && frontier.Count > 0; depth++)
        {
            var parents = frontier;
            var children = await _nodes.FindProjectedAsync(n => n.parentId != null && parents.Contains(n.parentId), n => n.id, ct);
            frontier = children.Where(ids.Add).ToList();
        }

        return ids.ToList();
    }

    public async Task<Result<IReadOnlyList<SkillMemberMatchDto>>> MatchMembersAsync(
        IReadOnlyList<string> slugs, string? viewerUserId, int limit, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit <= 0 ? DefaultLimit : limit, 1, MaxLimit);
        var requested = slugs.Where(slug => !string.IsNullOrWhiteSpace(slug)).Distinct().Take(MaxRequestedSkills).ToList();
        if (requested.Count == 0)
            return Result<IReadOnlyList<SkillMemberMatchDto>>.Success([]);

        // Each requested skill is a group of node ids (itself plus what sits beneath it); a member matches a group once.
        var groups = new List<(string Label, HashSet<string> Ids)>();
        foreach (var slug in requested)
        {
            var node = await _nodes.FindOneAsync(n => n.slug == slug, ct);
            if (node is null)
                continue;
            node = await FollowMergeAsync(node, ct);
            groups.Add((node.label, (await ExpandToIdsAsync([node.slug], ct)).ToHashSet()));
        }

        if (groups.Count == 0)
            return Result<IReadOnlyList<SkillMemberMatchDto>>.Success([]);

        var allIds = groups.SelectMany(group => group.Ids).Distinct().ToList();
        var held = await _userSkills.FindProjectedAsync(
            row => row.skillNodeId != null && allIds.Contains(row.skillNodeId),
            row => new { row.userId, row.skillNodeId, row.level }, ct);

        var ranked = held
            .Where(row => !_directory.Hides(row.userId) && row.userId != viewerUserId)
            .GroupBy(row => row.userId)
            .Select(member =>
            {
                var matched = groups.Where(group => member.Any(row => group.Ids.Contains(row.skillNodeId!))).Select(group => group.Label).ToList();
                return (UserId: member.Key, Matched: matched, Strength: member.Sum(row => row.level));
            })
            .OrderByDescending(member => member.Matched.Count)
            .ThenByDescending(member => member.Strength)
            .ThenBy(member => member.UserId, StringComparer.Ordinal)
            .Take(limit)
            .ToList();

        var ids = ranked.Select(member => member.UserId).ToList();
        var profiles = (await _users.FindProjectedAsync(u => ids.Contains(u.id), u => new { u.id, u.name, u.image }, ct))
            .ToDictionary(profile => profile.id);

        var result = ranked
            .Select(member =>
            {
                profiles.TryGetValue(member.UserId, out var profile);
                return new SkillMemberMatchDto
                {
                    UserId = member.UserId,
                    Name = profile?.name,
                    Image = profile?.image,
                    MatchedCount = member.Matched.Count,
                    RequestedCount = groups.Count,
                    MatchedSkills = member.Matched,
                };
            })
            .ToList();
        return Result<IReadOnlyList<SkillMemberMatchDto>>.Success(result);
    }

    private static SkillNodeDto ToDto(NodeRow row, bool created) => new()
    {
        Slug = row.Slug,
        Label = row.Label,
        Tier = row.Tier.ToString(),
        Status = row.Status.ToString(),
        ParentSlug = row.ParentSlug,
        Path = new[] { row.GrandparentLabel, row.ParentLabel }.Where(label => label is not null).Select(label => label!).ToList(),
        Created = created,
    };

    private async Task<SkillNodeDto> ToDtoAsync(SkillNode node, bool created, CancellationToken ct)
    {
        var id = node.id;
        var rows = await _nodes.FindProjectedAsync(n => n.id == id, NodeRowOf, ct);
        return ToDto(rows.First(), created);
    }
}
