// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in ReleaseTermsAcknowledgement.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("ReleaseTermsAcknowledgement")]
public partial class ReleaseTermsAcknowledgement
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string userId { get; set; } = string.Empty;

    [Required]
    public string tokenAllocationId { get; set; } = string.Empty;

    [Required]
    public string holdId { get; set; } = string.Empty;

    [Required]
    public long holdVersion { get; set; }

    [Required]
    public string definitionHash { get; set; } = string.Empty;

    [Required]
    public string disclosureVersionId { get; set; } = string.Empty;

    [Required]
    public DateTime acknowledgedAt { get; set; }

    [ForeignKey("userId")]
    public virtual User? User { get; set; }

    [ForeignKey("disclosureVersionId")]
    public virtual DisclosureVersion? DisclosureVersion { get; set; }

}
