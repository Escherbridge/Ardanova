namespace ArdaNova.Application.DTOs;

using System.Text.Json.Serialization;
using ArdaNova.Application.Geo;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;

public record ProjectCreatorDto
{
    public string Id { get; init; } = null!;
    public string? Name { get; init; }
    public string? Image { get; init; }
}

public record ProjectDto
{
    public string Id { get; init; } = null!;
    public WorkMode WorkMode { get; init; }
    public string? PlaceId { get; init; }
    /// <summary>The shared place shape; present for on-site and hybrid projects.</summary>
    public PlaceDto? Place { get; init; }
    public string Title { get; init; } = null!;
    public string Slug { get; init; } = null!;
    public string Description { get; init; } = null!;
    /// <summary>The one-line public ask; null on projects created before the field existed.</summary>
    public string? Summary { get; init; }
    public string ProblemStatement { get; init; } = null!;
    public string Solution { get; init; } = null!;
    public List<string> Categories { get; init; } = new();
    /// <summary>
    /// The derived SECTOR/PROJECT_TYPE fields as "#slug" chips (SR-03 Phase 3 §3), so the edit
    /// form's one hashtag field round-trips what create/edit last resolved. A free tag kept in
    /// <see cref="Tags"/> (one that named neither) is not repeated here.
    /// </summary>
    public List<string> Hashtags { get; init; } = new();
    public ProjectStatus Status { get; init; }
    public decimal? FundingGoal { get; init; }
    /// <summary>Unit <see cref="FundingGoal"/> is denominated in; dollars for every ask on this node.</summary>
    public string FundingGoalUnit { get; init; } = ProjectFundingUnits.Ledger;
    public decimal CurrentFunding { get; init; }
    public int SupportersCount { get; init; }
    public int VotesCount { get; init; }
    public int ViewsCount { get; init; }
    public bool Featured { get; init; }
    public string? Tags { get; init; }
    public string? Images { get; init; }
    public string? Videos { get; init; }
    public string? Documents { get; init; }
    /// <summary>Uploaded media as a JSON array of bucket paths with display metadata; "[]" when empty.</summary>
    public string MediaPaths { get; init; } = "[]";
    public string? TargetAudience { get; init; }
    public string? ExpectedImpact { get; init; }
    public string? Timeline { get; init; }
    public ProjectType ProjectType { get; init; }
    public ProjectDuration? Duration { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public DateTime? PublishedAt { get; init; }
    public DateTime? FundedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
    public bool CommerceEnabled { get; init; }
    public string? StorefrontDescription { get; init; }
    public string CreatedById { get; init; } = null!;
    public ProjectCreatorDto? CreatedBy { get; init; }
    public string? AssignedGuildId { get; init; }
}

/// <summary>One row of GET /api/projects/mine: the composer's attach picker and a card's subject, no long text.</summary>
public record ProjectMembershipDto
{
    public string Id { get; init; } = null!;
    public string Title { get; init; } = null!;
    public string Slug { get; init; } = null!;
    public string? Summary { get; init; }
    /// <summary>A DRAFT's cards are hidden from outsiders until publish, so the composer says when "Everyone" waits.</summary>
    public ProjectStatus Status { get; init; }
    public List<string> Categories { get; init; } = new();
}

public record CreateProjectDto
{
    /// <summary>Omit for remote work; on-site and hybrid need <see cref="Place"/>.</summary>
    public WorkMode? WorkMode { get; init; }
    public PlaceInput? Place { get; init; }
    [JsonIgnore]
    public string CreatedById { get; init; } = string.Empty;
    public required string Title { get; init; }
    public required string Description { get; init; }
    /// <summary>The one-line public ask.</summary>
    public string? Summary { get; init; }
    public required string ProblemStatement { get; init; }
    public required string Solution { get; init; }
    /// <summary>
    /// Direct category codes. Left for callers not using <see cref="Hashtags"/> yet (the one-hashtag
    /// form no longer sends this); ignored when <see cref="Hashtags"/> is provided.
    /// </summary>
    public List<string> Categories { get; init; } = new();
    /// <summary>
    /// Discovery hashtags (SR-03 Phase 3 §3). When provided (even empty), a FULL REPLACEMENT of
    /// Categories, ProjectType and Tags - resolved server-side against the active taxonomy: a
    /// SECTOR hit becomes a category, the first PROJECT_TYPE hit becomes ProjectType (absent ->
    /// the enum default below), everything else is kept as a free tag. Omit to post through the
    /// legacy Categories/ProjectType/Tags fields unchanged.
    /// </summary>
    public List<string>? Hashtags { get; init; }
    public decimal? FundingGoal { get; init; }
    /// <summary>Unit the goal is denominated in; omitted means dollars, the only unit accepted.</summary>
    public string? FundingGoalUnit { get; init; }
    public string? Tags { get; init; }
    public string? Images { get; init; }
    public string? Videos { get; init; }
    public string? Documents { get; init; }
    /// <summary>Uploaded media as a JSON array of bucket paths with display metadata.</summary>
    public string? MediaPaths { get; init; }
    public string? TargetAudience { get; init; }
    public string? ExpectedImpact { get; init; }
    public string? Timeline { get; init; }
    public ProjectType ProjectType { get; init; } = ProjectType.TEMPORARY;
    public ProjectDuration? Duration { get; init; }
    public bool CommerceEnabled { get; init; }
    public string? StorefrontDescription { get; init; }
}

public record UpdateProjectDto
{
    public WorkMode? WorkMode { get; init; }
    public PlaceInput? Place { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    /// <summary>The one-line public ask.</summary>
    public string? Summary { get; init; }
    public string? ProblemStatement { get; init; }
    public string? Solution { get; init; }
    /// <summary>Direct category codes; null leaves it alone. Ignored when <see cref="Hashtags"/> is provided.</summary>
    public List<string>? Categories { get; init; }
    /// <summary>
    /// Discovery hashtags (SR-03 Phase 3 §3). When provided (even empty), a FULL REPLACEMENT of
    /// Categories, ProjectType and Tags - removing a tag clears what it derived, including
    /// ProjectType resetting to the enum default when no PROJECT_TYPE tag remains. Null (the
    /// field omitted) leaves all three exactly as they were.
    /// </summary>
    public List<string>? Hashtags { get; init; }
    public ProjectStatus? Status { get; init; }
    public decimal? FundingGoal { get; init; }
    /// <summary>Unit the goal is denominated in; omitted leaves it alone, and only dollars are accepted.</summary>
    public string? FundingGoalUnit { get; init; }
    public string? Tags { get; init; }
    public string? Images { get; init; }
    public string? Videos { get; init; }
    public string? Documents { get; init; }
    /// <summary>Uploaded media as a JSON array of bucket paths with display metadata.</summary>
    public string? MediaPaths { get; init; }
    public string? TargetAudience { get; init; }
    public string? ExpectedImpact { get; init; }
    public string? Timeline { get; init; }
    public ProjectType? ProjectType { get; init; }
    public ProjectDuration? Duration { get; init; }
    public bool? CommerceEnabled { get; init; }
    public string? StorefrontDescription { get; init; }
}

public record ProjectTaskDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string Title { get; init; } = null!;
    public string? Description { get; init; }
    public TaskStatus Status { get; init; }
    public TaskPriority Priority { get; init; }
    public int? EstimatedHours { get; init; }
    public int? ActualHours { get; init; }
    public DateTime? DueDate { get; init; }
    public DateTime? CompletedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public string? AssignedToId { get; init; }
}

public record CreateProjectTaskDto
{
    public string ProjectId { get; init; } = string.Empty;
    public required string Title { get; init; }
    public string? Description { get; init; }
    public TaskPriority Priority { get; init; } = TaskPriority.MEDIUM;
    public int? EstimatedHours { get; init; }
    public DateTime? DueDate { get; init; }
    public string? AssignedToId { get; init; }
}

public record UpdateProjectTaskDto
{
    public string? Title { get; init; }
    public string? Description { get; init; }
    public TaskPriority? Priority { get; init; }
    public int? EstimatedHours { get; init; }
    public DateTime? DueDate { get; init; }
    public string? AssignedToId { get; init; }
}

public record ProjectResourceDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string Name { get; init; } = null!;
    public string? Description { get; init; }
    public int Quantity { get; init; }
    public decimal? EstimatedCost { get; init; }
    public decimal? RecurringCost { get; init; }
    public int? RecurringIntervalDays { get; init; }
    public bool IsRequired { get; init; }
    public bool IsObtained { get; init; }
    public DateTime CreatedAt { get; init; }
}

public record CreateProjectResourceDto
{
    public string ProjectId { get; init; } = string.Empty;
    public required string Name { get; init; }
    public string? Description { get; init; }
    public int Quantity { get; init; } = 1;
    public decimal? EstimatedCost { get; init; }
    public decimal? RecurringCost { get; init; }
    public int? RecurringIntervalDays { get; init; }
    public bool IsRequired { get; init; } = true;
}

public record UpdateProjectResourceDto
{
    public string? Name { get; init; }
    public string? Description { get; init; }
    public int? Quantity { get; init; }
    public decimal? EstimatedCost { get; init; }
    public decimal? RecurringCost { get; init; }
    public int? RecurringIntervalDays { get; init; }
    public bool? IsRequired { get; init; }
    public bool? IsObtained { get; init; }
}

public record ProjectMilestoneDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string Title { get; init; } = null!;
    public string? Description { get; init; }
    public DateTime? TargetDate { get; init; }
    public DateTime? CompletedAt { get; init; }
    public MilestoneStatus Status { get; init; }
    public Priority Priority { get; init; }
    public int Order { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

public record CreateProjectMilestoneDto
{
    [JsonIgnore]
    public string ProjectId { get; init; } = string.Empty;
    public required string Title { get; init; }
    public string? Description { get; init; }
    public DateTime? TargetDate { get; init; }
    public MilestoneStatus Status { get; init; } = MilestoneStatus.PLANNED;
    public Priority Priority { get; init; } = Priority.MEDIUM;
}

public record UpdateProjectMilestoneDto
{
    public string? Title { get; init; }
    public string? Description { get; init; }
    public DateTime? TargetDate { get; init; }
    public MilestoneStatus? Status { get; init; }
    public Priority? Priority { get; init; }
}

public record ProjectSupportDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string UserId { get; init; } = null!;
    public SupportType SupportType { get; init; }
    public decimal? MonthlyAmount { get; init; }
    public string? Message { get; init; }
    public bool IsActive { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

public record CreateProjectSupportDto
{
    public string ProjectId { get; init; } = string.Empty;
    public required string UserId { get; init; }
    public required SupportType SupportType { get; init; }
    public decimal? MonthlyAmount { get; init; }
    public string? Message { get; init; }
}

public record ProjectApplicationDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string UserId { get; init; } = null!;
    public string RoleTitle { get; init; } = null!;
    public string Message { get; init; } = null!;
    public string? Skills { get; init; }
    public string? Experience { get; init; }
    public string? Availability { get; init; }
    public ApplicationStatus Status { get; init; }
    public DateTime AppliedAt { get; init; }
    public DateTime? ReviewedAt { get; init; }
    public string? ReviewMessage { get; init; }
}

public record CreateProjectApplicationDto
{
    public string ProjectId { get; init; } = string.Empty;
    public required string UserId { get; init; }
    public required string RoleTitle { get; init; }
    public required string Message { get; init; }
    public string? Skills { get; init; }
    public string? Experience { get; init; }
    public string? Availability { get; init; }
}

public record ProjectCommentDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string UserId { get; init; } = null!;
    public string Content { get; init; } = null!;
    public string? ParentId { get; init; }
    public CommentTargetType TargetType { get; init; }
    public string TargetId { get; init; } = null!;
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public ProjectCommentAuthorDto? Author { get; init; }
}

public record ProjectCommentAuthorDto
{
    public string Id { get; init; } = null!;
    public string? Name { get; init; }
    public string? Image { get; init; }
}

public record CreateProjectCommentDto
{
    public string ProjectId { get; init; } = string.Empty;
    [JsonIgnore]
    public string UserId { get; init; } = string.Empty;
    public required string Content { get; init; }
    public string? ParentId { get; init; }
    public CommentTargetType TargetType { get; init; } = CommentTargetType.PROJECT;
    public string? TargetId { get; init; }
}

public record ProjectUpdateDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string UserId { get; init; } = null!;
    public string Title { get; init; } = null!;
    public string Content { get; init; } = null!;
    public string? Images { get; init; }
    public DateTime CreatedAt { get; init; }
}

public record CreateProjectUpdateDto
{
    public string ProjectId { get; init; } = string.Empty;
    public required string UserId { get; init; }
    public required string Title { get; init; }
    public required string Content { get; init; }
    public string? Images { get; init; }
}

public record ProjectTaskDependencyDto
{
    public string Id { get; init; } = null!;
    public string TaskId { get; init; } = null!;
    public string DependsOnId { get; init; } = null!;
}

public record CreateProjectTaskDependencyDto
{
    public required string TaskId { get; init; }
    public required string DependsOnId { get; init; }
}

public record ProjectEquityDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string UserId { get; init; } = null!;
    public decimal SharePercent { get; init; }
    public decimal InvestmentAmount { get; init; }
    public DateTime GrantedAt { get; init; }
}

public record CreateProjectEquityDto
{
    public string ProjectId { get; init; } = string.Empty;
    public required string UserId { get; init; }
    public required decimal SharePercent { get; init; }
    public required decimal InvestmentAmount { get; init; }
}

public record UpdateProjectEquityDto
{
    public decimal? SharePercent { get; init; }
    public decimal? InvestmentAmount { get; init; }
}

/// <summary>One project follow row (SR-03 Phase 3 §8-6). No follower-list DTO exists; there is no route that returns more than one.</summary>
public record ProjectFollowDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string UserId { get; init; } = null!;
    public DateTime CreatedAt { get; init; }
}

/// <summary>The signed-in viewer's own follow state on one project - never another user's; there is no route that takes an arbitrary userId.</summary>
public record ProjectFollowStatusDto
{
    public bool Following { get; init; }
}

/// <summary>The 409 body for a refused project delete: the message and the entity kinds still referencing the project.</summary>
public record ProjectDeletionBlockedDto
{
    public required string Error { get; init; }
    public string Code { get; init; } = "PROJECT_HAS_DEPENDENTS";
    public required IReadOnlyList<string> BlockedBy { get; init; }
}

public record ProjectMemberDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string UserId { get; init; } = null!;
    public ProjectRole Role { get; init; }
    public decimal ShareBalance { get; init; }
    public decimal VotingPower { get; init; }
    public DateTime JoinedAt { get; init; }
    public string? InvitedById { get; init; }
    public ProjectMemberUserDto? User { get; init; }
}

public record ProjectMemberUserDto
{
    public string Id { get; init; } = null!;
    public string? Name { get; init; }
    public string? Email { get; init; }
    public string? Image { get; init; }
}

public record CreateProjectMemberDto
{
    public string ProjectId { get; init; } = string.Empty;
    public required string UserId { get; init; }
    public required ProjectRole Role { get; init; }
    public string? InvitedById { get; init; }
}

public record UpdateProjectMemberDto
{
    public ProjectRole? Role { get; init; }
    public decimal? ShareBalance { get; init; }
    public decimal? VotingPower { get; init; }
}

public record ReviewProjectApplicationDto
{
    public required ApplicationStatus Status { get; init; }
    public string? ReviewMessage { get; init; }
}

public record ProjectInvitationDto
{
    public string Id { get; init; } = null!;
    public string ProjectId { get; init; } = null!;
    public string InvitedById { get; init; } = null!;
    public string? InvitedUserId { get; init; }
    public string? InvitedEmail { get; init; }
    public string Role { get; init; } = null!;
    public string? Message { get; init; }
    public string Status { get; init; } = null!;
    public string? Token { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? ExpiresAt { get; init; }
    public DateTime? RespondedAt { get; init; }
    public ProjectMemberUserDto? InvitedUser { get; init; }
    public ProjectMemberUserDto? InvitedBy { get; init; }
    public ProjectInvitationProjectDto? Project { get; init; }
}

public record ProjectInvitationProjectDto
{
    public string Id { get; init; } = null!;
    public string Title { get; init; } = null!;
    public string Slug { get; init; } = null!;
    public string? Images { get; init; }
}

public record CreateProjectInvitationDto
{
    public required string ProjectId { get; init; }
    public required string InvitedById { get; init; }
    public required string Role { get; init; }
    public string? InvitedUserId { get; init; }
    public string? InvitedEmail { get; init; }
    public string? Message { get; init; }
}
