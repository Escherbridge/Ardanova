// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in ReleaseMandateRearmEvent.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("ReleaseMandateRearmEvent")]
public partial class ReleaseMandateRearmEvent
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string tokenAllocationId { get; set; } = string.Empty;

    public string? holdId { get; set; }

    public string? actorUserId { get; set; }

    [Column(TypeName = "text")]
    public string? reason { get; set; }

    [Required]
    [Column(TypeName = "text")]
    public string mandateIdsJson { get; set; } = string.Empty;

    [Required]
    public string outcome { get; set; } = string.Empty;

    public string? refusalCode { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [ForeignKey("actorUserId")]
    public virtual User? ActorUser { get; set; }

}
