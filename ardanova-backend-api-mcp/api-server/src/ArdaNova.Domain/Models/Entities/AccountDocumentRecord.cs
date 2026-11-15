// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in AccountDocumentRecord.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("AccountDocumentRecord")]
public partial class AccountDocumentRecord
{

    [Key]
    public string id { get; set; } = string.Empty;

    [Required]
    public string userId { get; set; } = string.Empty;

    [Required]
    public string documentType { get; set; } = string.Empty;

    [Required]
    public string title { get; set; } = string.Empty;

    public DateTime? periodStart { get; set; }

    public DateTime? periodEnd { get; set; }

    [Required]
    [Column(TypeName = "text")]
    public string summaryJson { get; set; } = string.Empty;

    [Required]
    public string contentHash { get; set; } = string.Empty;

    public string? downloadUrl { get; set; }

    [Required]
    public DateTime generatedAt { get; set; }

}
