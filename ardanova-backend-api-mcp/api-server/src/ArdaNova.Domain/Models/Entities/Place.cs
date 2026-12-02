// Generated from database-architecture.dbml by generate:csharp - do not edit; hand-written members go in Place.Custom.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

[Table("Place")]
public partial class Place
{

    [Key]
    [Required]
    public string id { get; set; } = string.Empty;

    [Required]
    public string label { get; set; } = string.Empty;

    [Required]
    public double latitude { get; set; }

    [Required]
    public double longitude { get; set; }

    public string? locality { get; set; }

    public string? region { get; set; }

    public string? country { get; set; }

    public string? countryCode { get; set; }

    public double? serviceRadiusKm { get; set; }

    [Required]
    public bool isApproximate { get; set; }

    [Required]
    public string source { get; set; } = string.Empty;

    [Required]
    public DateTime createdAt { get; set; }

}
