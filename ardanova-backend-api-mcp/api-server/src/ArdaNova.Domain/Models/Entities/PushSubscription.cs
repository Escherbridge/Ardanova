// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in PushSubscription.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("PushSubscription")]
public partial class PushSubscription
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string userId { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "text")]
    public string endpoint { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "text")]
    public string p256dh { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "text")]
    public string auth { get; set; } = string.Empty;

    [Column(TypeName = "text")]
    public string? userAgent { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime lastSeenAt { get; set; }

    public DateTime? lastFailedAt { get; set; }

    public DateTime? revokedAt { get; set; }

    [ForeignKey("userId")]
    public virtual User? User { get; set; }

}
