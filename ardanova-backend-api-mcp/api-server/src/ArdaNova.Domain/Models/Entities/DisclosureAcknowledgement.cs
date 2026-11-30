// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in DisclosureAcknowledgement.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("DisclosureAcknowledgement")]
public partial class DisclosureAcknowledgement
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string userId { get; set; } = string.Empty;

    [Required]
    public string disclosureVersionId { get; set; } = string.Empty;

    [Required]
    public string contextKey { get; set; } = string.Empty;

    [Required]
    public DateTime acceptedAt { get; set; }

    public virtual ICollection<FundingIntent> FundingIntents { get; set; } = new List<FundingIntent>();

    [ForeignKey("userId")]
    public virtual User? User { get; set; }

    [ForeignKey("disclosureVersionId")]
    public virtual DisclosureVersion? DisclosureVersion { get; set; }

}
