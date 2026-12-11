// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in WebhookDelivery.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("WebhookDelivery")]
public partial class WebhookDelivery
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string subscriptionId { get; set; } = string.Empty;

    [Required]
    public string eventId { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string eventType { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "text")]
    public string payloadJson { get; set; } = string.Empty;

    [Required]
    public int attemptCount { get; set; }

    [Required]
    [MaxLength(24)]
    public string status { get; set; } = string.Empty;

    public int? lastHttpStatus { get; set; }

    [Column(TypeName = "text")]
    public string? lastError { get; set; }

    public DateTime? nextAttemptAt { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    public DateTime? deliveredAt { get; set; }

    [ForeignKey("subscriptionId")]
    public virtual WebhookSubscription? Subscription { get; set; }

}
