// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in AgentToken.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(tokenHash), IsUnique = true)]
[Table("AgentToken")]
public partial class AgentToken
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string userId { get; set; } = string.Empty;

    [Required]
    [MaxLength(120)]
    public string label { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string tokenHash { get; set; } = string.Empty;

    [Required]
    [MaxLength(16)]
    public string tokenPrefix { get; set; } = string.Empty;

    [Required]
    public string[] scopes { get; set; } = System.Array.Empty<string>();

    [Required]
    public DateTime expiresAt { get; set; }

    public DateTime? lastUsedAt { get; set; }

    public DateTime? revokedAt { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [ForeignKey("userId")]
    public virtual User? User { get; set; }

}
