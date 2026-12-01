// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in DisclosureVersion.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("DisclosureVersion")]
public partial class DisclosureVersion
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string scope { get; set; } = string.Empty;

    [Required]
    public string version { get; set; } = string.Empty;

    [Required]
    public string textHash { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "text")]
    public string body { get; set; } = string.Empty;

    [Required]
    public DateTime publishedAt { get; set; }

    public DateTime? supersededAt { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    public virtual ICollection<DisclosureAcknowledgement> DisclosureAcknowledgements { get; set; } = new List<DisclosureAcknowledgement>();

    public virtual ICollection<ReleaseTermsAcknowledgement> ReleaseTermsAcknowledgements { get; set; } = new List<ReleaseTermsAcknowledgement>();

}
