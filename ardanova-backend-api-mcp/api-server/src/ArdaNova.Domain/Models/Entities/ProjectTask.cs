// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in ProjectTask.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(opportunityId), IsUnique = true)]
[Table("ProjectTask")]
public partial class ProjectTask
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string projectId { get; set; } = string.Empty;

    public string? pbiId { get; set; }

    public string? featureId { get; set; }

    public string? sprintId { get; set; }

    public string? epicId { get; set; }

    public string? milestoneId { get; set; }

    public string? guildId { get; set; }

    [Required]
    public string title { get; set; } = string.Empty;

    [Column(TypeName = "text")]
    public string? description { get; set; }

    [Required]
    public ArdaNova.Domain.Models.Enums.TaskStatus status { get; set; }

    [Required]
    public TaskPriority priority { get; set; }

    [Required]
    public TaskType taskType { get; set; }

    public EffortEstimate? effortEstimate { get; set; }

    public int? estimatedHours { get; set; }

    public int? actualHours { get; set; }

    [Precision(18, 8)]
    public decimal? equityReward { get; set; }

    [Required]
    public EscrowStatus escrowStatus { get; set; }

    public DateTime? dueDate { get; set; }

    public DateTime? completedAt { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime updatedAt { get; set; }

    public string? assignedToId { get; set; }

    public string? opportunityId { get; set; }

    [Required]
    public WorkMode workMode { get; set; }

    public string? placeId { get; set; }

    [ForeignKey("projectId")]
    public virtual Project? Project { get; set; }

    [ForeignKey("assignedToId")]
    public virtual User? AssignedTo { get; set; }

    [ForeignKey("pbiId")]
    public virtual ProductBacklogItem? Pbi { get; set; }

    [ForeignKey("featureId")]
    public virtual Feature? Feature { get; set; }

    [ForeignKey("sprintId")]
    public virtual Sprint? Sprint { get; set; }

    [ForeignKey("epicId")]
    public virtual Epic? Epic { get; set; }

    [ForeignKey("milestoneId")]
    public virtual ProjectMilestone? Milestone { get; set; }

    [ForeignKey("guildId")]
    public virtual Guild? Guild { get; set; }

    [ForeignKey("opportunityId")]
    public virtual Opportunity? Opportunity { get; set; }

    public virtual ICollection<TaskCompensation> TaskCompensations { get; set; } = new List<TaskCompensation>();

    public virtual ICollection<TaskSubmission> TaskSubmissions { get; set; } = new List<TaskSubmission>();

    public virtual ICollection<TaskEscrow> TaskEscrows { get; set; } = new List<TaskEscrow>();

    public virtual ICollection<Post> Posts { get; set; } = new List<Post>();

    public virtual ICollection<Opportunity> Opportunities { get; set; } = new List<Opportunity>();

    public virtual ICollection<EconomicSettlement> EconomicSettlements { get; set; } = new List<EconomicSettlement>();

    public virtual ICollection<TaskCommerceAgreement> TaskCommerceAgreements { get; set; } = new List<TaskCommerceAgreement>();

    public virtual ICollection<ProjectTaskDependency> ProjectTaskDependenciesAsTask { get; set; } = new List<ProjectTaskDependency>();

    public virtual ICollection<ProjectTaskDependency> ProjectTaskDependenciesAsDependsOn { get; set; } = new List<ProjectTaskDependency>();

}
