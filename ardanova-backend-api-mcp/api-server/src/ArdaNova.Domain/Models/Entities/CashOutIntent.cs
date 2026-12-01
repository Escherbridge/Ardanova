// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in CashOutIntent.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(nodeIntentId), IsUnique = true)]
[Index(nameof(reversalReceiptReference), IsUnique = true)]
[Table("CashOutIntent")]
public partial class CashOutIntent
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string userId { get; set; } = string.Empty;

    [Required]
    public string avatarId { get; set; } = string.Empty;

    [Required]
    public string requestKey { get; set; } = string.Empty;

    [Required]
    public long amountMinorUnits { get; set; }

    [Required]
    public string currencyCode { get; set; } = string.Empty;

    [Required]
    public CashOutIntentState state { get; set; }

    public string? nodeIntentId { get; set; }

    public string? nodeStatus { get; set; }

    public string? failureCode { get; set; }

    public DateTime? lastCheckedAt { get; set; }

    public DateTime? paidAt { get; set; }

    public DateTime? reversedAt { get; set; }

    public string? reversalReasonCode { get; set; }

    public string? reversalReceiptReference { get; set; }

    public DateTime? resolvedAt { get; set; }

    [Required]
    public int attemptCount { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime updatedAt { get; set; }

    [ForeignKey("userId")]
    public virtual User? User { get; set; }

}
