// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in OpportunitySkill.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("OpportunitySkill")]
public partial class OpportunitySkill
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string opportunityId { get; set; } = string.Empty;

    [Required]
    public string skillNodeId { get; set; } = string.Empty;

    [Required]
    public DateTime createdAt { get; set; }

    [ForeignKey("opportunityId")]
    public virtual Opportunity? Opportunity { get; set; }

    [ForeignKey("skillNodeId")]
    public virtual SkillNode? SkillNode { get; set; }

}
