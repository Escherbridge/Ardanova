// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in ReleaseMandateAttempt.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(windowKey), IsUnique = true)]
[Index(nameof(requestKey), IsUnique = true)]
[Index(nameof(nodeReceiptReference), IsUnique = true)]
[Table("ReleaseMandateAttempt")]
public partial class ReleaseMandateAttempt
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string tokenAllocationId { get; set; } = string.Empty;

    [Required]
    public string holdId { get; set; } = string.Empty;

    [Required]
    public string windowKey { get; set; } = string.Empty;

    [Required]
    public string requestKey { get; set; } = string.Empty;

    [Required]
    public ReleaseMandateAttemptState state { get; set; }

    [Required]
    public int attemptCount { get; set; }

    public DateTime? nextAttemptAt { get; set; }

    public DateTime? leaseUntil { get; set; }

    public string? nodeReceiptReference { get; set; }

    public string? failureCode { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime updatedAt { get; set; }

}
