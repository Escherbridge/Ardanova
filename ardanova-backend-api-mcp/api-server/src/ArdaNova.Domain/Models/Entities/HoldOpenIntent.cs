// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in HoldOpenIntent.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(holdId), IsUnique = true)]
[Table("HoldOpenIntent")]
public partial class HoldOpenIntent
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string holdChain { get; set; } = string.Empty;

    [Required]
    public string holdId { get; set; } = string.Empty;

    [Required]
    public string purpose { get; set; } = string.Empty;

    [Required]
    public string assetId { get; set; } = string.Empty;

    [Required]
    public string amountBaseUnits { get; set; } = string.Empty;

    public string? reservePartition { get; set; }

    public string? recipientAvatarId { get; set; }

    public string? recipientUserId { get; set; }

    public string? projectTokenConfigId { get; set; }

    public string? taskCommerceAgreementId { get; set; }

    public string? tokenAllocationId { get; set; }

    [Required]
    public HoldOpenIntentState state { get; set; }

    public string? nodeState { get; set; }

    [Required]
    public int sweepAttemptCount { get; set; }

    public DateTime? lastSweptAt { get; set; }

    public DateTime? nextSweepAt { get; set; }

    public string? failureCode { get; set; }

    public DateTime? resolvedAt { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime updatedAt { get; set; }

}
