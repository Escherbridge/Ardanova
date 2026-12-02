// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in SkillNode.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(slug), IsUnique = true)]
[Table("SkillNode")]
public partial class SkillNode
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string slug { get; set; } = string.Empty;

    [Required]
    public string label { get; set; } = string.Empty;

    [Required]
    public SkillTier tier { get; set; }

    public string? parentId { get; set; }

    [Required]
    public int sortOrder { get; set; }

    [Column(TypeName = "text")]
    public string? aliases { get; set; }

    [Required]
    public SkillStatus status { get; set; }

    public string? mergedIntoId { get; set; }

    public string? createdByUserId { get; set; }

    [Required]
    public bool isActive { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime updatedAt { get; set; }

    public virtual ICollection<UserSkill> UserSkills { get; set; } = new List<UserSkill>();

    [ForeignKey("parentId")]
    [InverseProperty("SkillNodesAsParent")]
    public virtual SkillNode? Parent { get; set; }

    [ForeignKey("mergedIntoId")]
    [InverseProperty("SkillNodesAsMergedInto")]
    public virtual SkillNode? MergedInto { get; set; }

    [ForeignKey("createdByUserId")]
    public virtual User? CreatedByUser { get; set; }

    public virtual ICollection<OpportunitySkill> OpportunitySkills { get; set; } = new List<OpportunitySkill>();

    public virtual ICollection<SkillNode> SkillNodesAsParent { get; set; } = new List<SkillNode>();

    public virtual ICollection<SkillNode> SkillNodesAsMergedInto { get; set; } = new List<SkillNode>();

}
