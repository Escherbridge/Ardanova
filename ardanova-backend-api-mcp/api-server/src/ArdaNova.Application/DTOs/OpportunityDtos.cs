namespace ArdaNova.Application.DTOs;

using ArdaNova.Application.Geo;
using ArdaNova.Domain.Models.Enums;

public record OpportunityDto
{
    public string Id { get; init; } = null!;
    public string Title { get; init; } = null!;
    public string Slug { get; init; } = null!;
    public string Description { get; init; } = null!;
    public OpportunityType Type { get; init; }
    public OpportunityStatus Status { get; init; }
    public ExperienceLevel ExperienceLevel { get; init; }
    public string? Requirements { get; init; }
    public string? Skills { get; init; }
    /// <summary>The taxonomy skills this asks for; <see cref="Skills"/> keeps the same labels as text for older readers.</summary>
    public IReadOnlyList<SkillRefDto> RequiredSkills { get; init; } = [];
    public string? Benefits { get; init; }
    public string? Location { get; init; }
    public bool IsRemote { get; init; }
    public WorkMode WorkMode { get; init; }
    public string? PlaceId { get; init; }
    /// <summary>The shared place shape; present for on-site and hybrid work.</summary>
    public PlaceDto? Place { get; init; }
    public decimal? Compensation { get; init; }
    public string? CompensationDetails { get; init; }
    public decimal? EquityPercent { get; init; }
    public bool IsOpenForApplications { get; init; }
    public DateTime? Deadline { get; init; }
    public int? MaxApplications { get; init; }
    public int ApplicationsCount { get; init; }
    public string? CoverImage { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
    public string PosterId { get; init; } = null!;
    public string? GuildId { get; init; }
    public string? ProjectId { get; init; }
    public string? TaskId { get; init; }
    public OpportunityOrigin Origin { get; init; }
    public ProjectRole? ProjectRole { get; init; }
    public OpportunityPosterDto? Poster { get; init; }
    public OpportunitySourceDto? Source { get; init; }
    public OpportunityTaskDto? Task { get; init; }
}

public record OpportunityTaskDto
{
    public string Id { get; init; } = null!;
    public string Title { get; init; } = null!;
    public TaskStatus Status { get; init; }
    public TaskPriority Priority { get; init; }
    public TaskType TaskType { get; init; }
    public int? EstimatedHours { get; init; }
    public string? PbiId { get; init; }
}

public record OpportunityPosterDto
{
    public string Id { get; init; } = null!;
    public string? Name { get; init; }
    public string? Image { get; init; }
}

public record OpportunitySourceDto
{
    public string Type { get; init; } = null!; // "guild" | "project"
    public string Id { get; init; } = null!;
    public string Name { get; init; } = null!;
    public string? Logo { get; init; }
    public string Slug { get; init; } = null!;
}

public record CreateOpportunityDto
{
    public string PosterId { get; init; } = string.Empty;
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required OpportunityType Type { get; init; }
    public required ExperienceLevel ExperienceLevel { get; init; }
    public string? Requirements { get; init; }
    public string? Skills { get; init; }
    /// <summary>Picked taxonomy skills; when set they replace <see cref="Skills"/>.</summary>
    public IReadOnlyList<string>? SkillSlugs { get; init; }
    public string? Benefits { get; init; }
    public string? Location { get; init; }
    public bool IsRemote { get; init; } = true;
    /// <summary>Where the work happens; omit for remote. On-site and hybrid need <see cref="Place"/>.</summary>
    public WorkMode? WorkMode { get; init; }
    public PlaceInput? Place { get; init; }
    public decimal? Compensation { get; init; }
    public string? CompensationDetails { get; init; }
    public decimal? EquityPercent { get; init; }
    public bool IsOpenForApplications { get; init; }
    public DateTime? Deadline { get; init; }
    public int? MaxApplications { get; init; }
    public string? CoverImage { get; init; }
    public string? GuildId { get; init; }
    public string? ProjectId { get; init; }
    public string? TaskId { get; init; }
    public OpportunityOrigin Origin { get; init; } = OpportunityOrigin.TEAM_POSITION;
    public ProjectRole? ProjectRole { get; init; }
}

public record UpdateOpportunityDto
{
    /// <summary>The signed editor; set by the controller, never read from the body. Skills the edit creates are attributed to this member.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? EditorId { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public OpportunityType? Type { get; init; }
    public OpportunityStatus? Status { get; init; }
    public ExperienceLevel? ExperienceLevel { get; init; }
    public string? Requirements { get; init; }
    public string? Skills { get; init; }
    /// <summary>Picked taxonomy skills; null leaves the skills alone, an empty list clears them.</summary>
    public IReadOnlyList<string>? SkillSlugs { get; init; }
    public string? Benefits { get; init; }
    public string? Location { get; init; }
    public bool? IsRemote { get; init; }
    public WorkMode? WorkMode { get; init; }
    public PlaceInput? Place { get; init; }
    public decimal? Compensation { get; init; }
    public string? CompensationDetails { get; init; }
    public DateTime? Deadline { get; init; }
    public int? MaxApplications { get; init; }
    public string? CoverImage { get; init; }
    public ProjectRole? ProjectRole { get; init; }
}

public record OpportunityApplicationDto
{
    public string Id { get; init; } = null!;
    public string OpportunityId { get; init; } = null!;
    public string ApplicantId { get; init; } = null!;
    public string CoverLetter { get; init; } = null!;
    public string? Portfolio { get; init; }
    public string? AdditionalInfo { get; init; }
    public ApplicationStatus Status { get; init; }
    public string? ReviewNotes { get; init; }
    public DateTime AppliedAt { get; init; }
    public DateTime? ReviewedAt { get; init; }
    public OpportunityApplicationApplicantDto? Applicant { get; init; }
}

public record OpportunityApplicationApplicantDto
{
    public string Id { get; init; } = null!;
    public string? Name { get; init; }
    public string? Image { get; init; }
    public string? Email { get; init; }
}

public record ApplyToOpportunityDto
{
    public string ApplicantId { get; init; } = string.Empty;
    public required string CoverLetter { get; init; }
    public string? Portfolio { get; init; }
    public string? AdditionalInfo { get; init; }
}

public record UpdateApplicationStatusDto
{
    public required ApplicationStatus Status { get; init; }
    public string? ReviewNotes { get; init; }
}

// ===== Opportunity Updates =====

public record OpportunityUpdateDto
{
    public string Id { get; init; } = null!;
    public string OpportunityId { get; init; } = null!;
    public string UserId { get; init; } = null!;
    public string Title { get; init; } = null!;
    public string Content { get; init; } = null!;
    public string? Images { get; init; }
    public DateTime CreatedAt { get; init; }
    public OpportunityUpdateAuthorDto? User { get; init; }
}

public record OpportunityUpdateAuthorDto
{
    public string Id { get; init; } = null!;
    public string? Name { get; init; }
    public string? Image { get; init; }
}

public record CreateOpportunityUpdateDto
{
    public string OpportunityId { get; init; } = string.Empty;
    public string UserId { get; init; } = string.Empty;
    public required string Title { get; init; }
    public required string Content { get; init; }
    public string? Images { get; init; }
}

// ===== Opportunity Comments =====

public record OpportunityCommentDto
{
    public string Id { get; init; } = null!;
    public string OpportunityId { get; init; } = null!;
    public string UserId { get; init; } = null!;
    public string Content { get; init; } = null!;
    public string? ParentId { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public OpportunityCommentAuthorDto? Author { get; init; }
}

public record OpportunityCommentAuthorDto
{
    public string Id { get; init; } = null!;
    public string? Name { get; init; }
    public string? Image { get; init; }
    public string? Email { get; init; }
}

public record CreateOpportunityCommentDto
{
    public string OpportunityId { get; init; } = string.Empty;
    public string UserId { get; init; } = string.Empty;
    public required string Content { get; init; }
    public string? ParentId { get; init; }
}

/// <summary>Whether the signed viewer may manage an opportunity (post, open, review applicants).</summary>
public sealed record OpportunityViewerManagementDto(bool CanManage);
