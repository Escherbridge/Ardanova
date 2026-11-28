// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in OwnershipReceiptRecord.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(receiptNumber), IsUnique = true)]
[Table("OwnershipReceiptRecord")]
public partial class OwnershipReceiptRecord
{

    [Key]
    public string id { get; set; } = string.Empty;

    [Required]
    public string userId { get; set; } = string.Empty;

    public string? projectId { get; set; }

    public string? projectTokenConfigId { get; set; }

    [Required]
    public string holderClass { get; set; } = string.Empty;

    [Required]
    public string receiptNumber { get; set; } = string.Empty;

    [Required]
    public string allocationOrSaleId { get; set; } = string.Empty;

    [Required]
    public string unitsAmount { get; set; } = string.Empty;

    [Required]
    public long fiatMinorUnits { get; set; }

    [Required]
    public string currencyCode { get; set; } = string.Empty;

    [Required]
    public string contentHash { get; set; } = string.Empty;

    public string? azoaReceiptId { get; set; }

    [Required]
    public string verificationStatus { get; set; } = string.Empty;

    [Required]
    public DateTime issuedAt { get; set; }

}
