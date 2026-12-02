namespace ArdaNova.Application.DTOs;

/// <summary>One node of the skill tree. See Services/Implementations/AGENTS.md §Skills.</summary>
public record SkillNodeDto
{
    public string Slug { get; init; } = null!;
    public string Label { get; init; } = null!;
    /// <summary>CATEGORY, SPECIALTY or SKILL.</summary>
    public string Tier { get; init; } = null!;
    /// <summary>CURATED or UNREVIEWED (a member added it); merged nodes are never returned.</summary>
    public string Status { get; init; } = null!;
    public string? ParentSlug { get; init; }
    /// <summary>Labels from the top down to this node's parent ("Design &amp; Creative", "UX &amp; Product Design").</summary>
    public IReadOnlyList<string> Path { get; init; } = [];
    /// <summary>True when this call created the node; false when an existing one was returned.</summary>
    public bool Created { get; init; }
}

/// <summary>A skill as it is attached to something: enough to show a chip and to pre-select it in the picker.</summary>
public record SkillRefDto
{
    public string Slug { get; init; } = null!;
    public string Label { get; init; } = null!;
}

public record AddCustomSkillDto
{
    public required string Label { get; init; }
    /// <summary>Optional SPECIALTY to file the new skill under.</summary>
    public string? ParentSlug { get; init; }
}

public record MergeSkillDto
{
    public required string IntoSlug { get; init; }
}

/// <summary>A member who has at least one of the asked-for skills, best match first.</summary>
public record SkillMemberMatchDto
{
    public string UserId { get; init; } = null!;
    public string? Name { get; init; }
    public string? Image { get; init; }
    public int MatchedCount { get; init; }
    public int RequestedCount { get; init; }
    public IReadOnlyList<string> MatchedSkills { get; init; } = [];
}
