// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in Tag.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Index(nameof(slug), IsUnique = true)]
[Table("Tag")]
public partial class Tag
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string slug { get; set; } = string.Empty;

    [Required]
    public string label { get; set; } = string.Empty;

    [Required]
    [MaxLength(16)]
    public string kind { get; set; } = string.Empty;

    [Column(TypeName = "text")]
    public string? description { get; set; }

    public string? parentId { get; set; }

    public string? sectorCode { get; set; }

    [MaxLength(24)]
    public string? colorToken { get; set; }

    [Required]
    public int sortOrder { get; set; }

    [Required]
    public bool isActive { get; set; }

    [Required]
    public DateTime createdAt { get; set; }

    [Required]
    public DateTime updatedAt { get; set; }

    [ForeignKey("parentId")]
    public virtual Tag? Parent { get; set; }

    public virtual ICollection<ProjectTag> ProjectTags { get; set; } = new List<ProjectTag>();

}
