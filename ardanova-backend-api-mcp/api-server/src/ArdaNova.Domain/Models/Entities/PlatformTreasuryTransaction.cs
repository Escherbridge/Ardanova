// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in PlatformTreasuryTransaction.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(requestKey), IsUnique = true)]
[Table("PlatformTreasuryTransaction")]
public partial class PlatformTreasuryTransaction
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public PlatformTreasuryTransactionType type { get; set; }

    [Required]
    public double amount { get; set; }

    public string? fromBucket { get; set; }

    public string? toBucket { get; set; }

    public string? relatedProjectId { get; set; }

    public string? relatedPayoutRequestId { get; set; }

    public string? description { get; set; }

    [Required]
    public double balanceAfter { get; set; }

    [Required]
    public long amountMinorUnits { get; set; }

    public long? balanceAfterMinorUnits { get; set; }

    public string? azoaOperationId { get; set; }

    public string? azoaIdempotencyKey { get; set; }

    public string? azoaReceiptReference { get; set; }

    public string? chainAssetId { get; set; }

    public string? projectTreasuryAddress { get; set; }

    public long? platformAmountBaseUnits { get; set; }

    public string? requestKey { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

}
