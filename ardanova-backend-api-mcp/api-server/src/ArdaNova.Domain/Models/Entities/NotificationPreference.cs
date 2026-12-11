// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in NotificationPreference.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("NotificationPreference")]
public partial class NotificationPreference
{

    [Key]
    [Required]
    public string userId { get; set; } = string.Empty;

    [Required]
    public bool emailEnabled { get; set; }

    [Required]
    public bool pushEnabled { get; set; }

    [MaxLength(5)]
    public string? quietStart { get; set; }

    [MaxLength(5)]
    public string? quietEnd { get; set; }

    [Required]
    [MaxLength(64)]
    public string timezone { get; set; } = string.Empty;

    [Required]
    public DateTime updatedAt { get; set; }

    [ForeignKey("userId")]
    public virtual User? User { get; set; }

}
