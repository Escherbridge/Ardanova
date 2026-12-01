// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in Post.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(taskId), IsUnique = true)]
[Table("Post")]
public partial class Post
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string authorId { get; set; } = string.Empty;

    public string? projectId { get; set; }

    public string? guildId { get; set; }

    [Required]
    public PostType type { get; set; }

    [Required]
    public PostVisibility visibility { get; set; }

    public string? title { get; set; }

    [Required]
    [Column(TypeName = "text")]
    public string content { get; set; } = string.Empty;

    [Column(TypeName = "jsonb")]
    public string? metadata { get; set; }

    [Required]
    public int likesCount { get; set; }

    [Required]
    public int commentsCount { get; set; }

    [Required]
    public int sharesCount { get; set; }

    [Required]
    public int viewsCount { get; set; }

    [Required]
    public bool isPinned { get; set; }

    [Required]
    public bool isTrending { get; set; }

    [Required]
    [Precision(18, 8)]
    public decimal trendingScore { get; set; }

    public int? trendingRank { get; set; }

    public DateTime? trendingAt { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime updatedAt { get; set; }

    public FeedSourceType? sourceType { get; set; }

    public string? sourceId { get; set; }

    public string? opportunityId { get; set; }

    public string? eventId { get; set; }

    public DateTime? retractedAt { get; set; }

    [Required]
    public string[] hashtags { get; set; } = System.Array.Empty<string>();

    public string? taskId { get; set; }

    public FeedSubjectKind? subjectKind { get; set; }

    public string? subjectId { get; set; }

    public DateTime? lastActivityAt { get; set; }

    public string? activityState { get; set; }

    [Required]
    public int activityCount { get; set; }

    [Column(TypeName = "jsonb")]
    public string? snapshot { get; set; }

    public virtual ICollection<Notification> Notifications { get; set; } = new List<Notification>();

    public virtual ICollection<FeedActivity> FeedActivities { get; set; } = new List<FeedActivity>();

    [ForeignKey("authorId")]
    public virtual User? Author { get; set; }

    [ForeignKey("projectId")]
    public virtual Project? Project { get; set; }

    [ForeignKey("guildId")]
    public virtual Guild? Guild { get; set; }

    [ForeignKey("opportunityId")]
    public virtual Opportunity? Opportunity { get; set; }

    [ForeignKey("eventId")]
    public virtual Event? Event { get; set; }

    [ForeignKey("taskId")]
    public virtual ProjectTask? Task { get; set; }

    public virtual ICollection<PostMedia> PostMedias { get; set; } = new List<PostMedia>();

    public virtual ICollection<PostLike> PostLikes { get; set; } = new List<PostLike>();

    public virtual ICollection<PostComment> PostComments { get; set; } = new List<PostComment>();

    public virtual ICollection<PostBookmark> PostBookmarks { get; set; } = new List<PostBookmark>();

    public virtual ICollection<PostShare> PostShares { get; set; } = new List<PostShare>();

}
