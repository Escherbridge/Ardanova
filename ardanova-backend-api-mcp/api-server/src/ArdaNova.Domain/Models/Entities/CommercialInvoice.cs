// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in CommercialInvoice.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(invoiceNumber), IsUnique = true)]
[Table("CommercialInvoice")]
public partial class CommercialInvoice
{

    [Key]
    public string id { get; set; } = string.Empty;

    [Required]
    public string userId { get; set; } = string.Empty;

    public string? projectId { get; set; }

    [Required]
    public string invoiceNumber { get; set; } = string.Empty;

    [Required]
    public string title { get; set; } = string.Empty;

    [Required]
    public string currencyCode { get; set; } = string.Empty;

    [Required]
    public long subtotalMinorUnits { get; set; }

    [Required]
    public long feeMinorUnits { get; set; }

    [Required]
    public long totalMinorUnits { get; set; }

    [Required]
    public string status { get; set; } = string.Empty;

    public DateTime? dueAt { get; set; }

    public string? signedPaymentLink { get; set; }

    [Required]
    [Column(TypeName = "text")]
    public string lineItemsJson { get; set; } = string.Empty;

    [Required]
    public DateTime createdAt { get; set; }

    public DateTime? paidAt { get; set; }

    public DateTime? voidedAt { get; set; }

}
