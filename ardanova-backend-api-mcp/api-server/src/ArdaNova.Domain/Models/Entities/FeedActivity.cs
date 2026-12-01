// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in FeedActivity.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(sourceKey), IsUnique = true)]
[Table("FeedActivity")]
public partial class FeedActivity
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string postId { get; set; } = string.Empty;

    [Required]
    public string kind { get; set; } = string.Empty;

    public string? state { get; set; }

    [Column(TypeName = "text")]
    public string? text { get; set; }

    public string? actorId { get; set; }

    [Required]
    public DateTime occurredAt { get; set; }

    [Required]
    public string sourceKey { get; set; } = string.Empty;

    [Required]
    public DateTime createdAt { get; set; }

    [ForeignKey("postId")]
    public virtual Post? Post { get; set; }

    [ForeignKey("actorId")]
    public virtual User? Actor { get; set; }

}
