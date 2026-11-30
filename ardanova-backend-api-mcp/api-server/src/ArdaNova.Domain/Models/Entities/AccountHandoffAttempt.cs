// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in AccountHandoffAttempt.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(requestId), IsUnique = true)]
[Table("AccountHandoffAttempt")]
public partial class AccountHandoffAttempt
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string userId { get; set; } = string.Empty;

    [Required]
    public string requestId { get; set; } = string.Empty;

    [Required]
    public AccountHandoffAttemptState state { get; set; }

    public DateTime? expiresAt { get; set; }

    public string? previousAttemptId { get; set; }

    public DateTime? lastCheckedAt { get; set; }

    public DateTime? resolvedAt { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime updatedAt { get; set; }

    [ForeignKey("userId")]
    public virtual User? User { get; set; }

}
