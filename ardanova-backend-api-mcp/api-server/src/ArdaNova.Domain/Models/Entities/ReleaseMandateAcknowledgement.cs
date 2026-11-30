// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in ReleaseMandateAcknowledgement.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(mandateId), IsUnique = true)]
[Table("ReleaseMandateAcknowledgement")]
public partial class ReleaseMandateAcknowledgement
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string tokenAllocationId { get; set; } = string.Empty;

    [Required]
    public string mandateId { get; set; } = string.Empty;

    [Required]
    public string acknowledgedByUserId { get; set; } = string.Empty;

    [Required]
    public DateTime acknowledgedAt { get; set; }

    [Column(TypeName = "text")]
    public string? note { get; set; }

    [ForeignKey("acknowledgedByUserId")]
    public virtual User? AcknowledgedByUser { get; set; }

}
