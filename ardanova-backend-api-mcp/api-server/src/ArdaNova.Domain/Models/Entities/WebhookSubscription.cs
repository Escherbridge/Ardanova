// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in WebhookSubscription.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("WebhookSubscription")]
public partial class WebhookSubscription
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string ownerUserId { get; set; } = string.Empty;

    [Required]
    [MaxLength(16)]
    public string scopeType { get; set; } = string.Empty;

    [Required]
    public string scopeId { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "text")]
    public string targetUrl { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "text")]
    public string signingSecretEnc { get; set; } = string.Empty;

    [Required]
    [MaxLength(16)]
    public string secretPrefix { get; set; } = string.Empty;

    [Required]
    public string[] eventTypes { get; set; } = System.Array.Empty<string>();

    [Required]
    public bool active { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime updatedAt { get; set; }

    [ForeignKey("ownerUserId")]
    public virtual User? OwnerUser { get; set; }

    public virtual ICollection<WebhookDelivery> WebhookDeliveries { get; set; } = new List<WebhookDelivery>();

}
