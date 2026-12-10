namespace ArdaNova.Application.DTOs;

using System.Text.Json.Serialization;
using ArdaNova.Domain.Models.Enums;

public record UserDto
{
    public string Id { get; init; } = string.Empty;
    public string Email { get; init; } = null!;
    public DateTime? EmailVerified { get; init; }
    public string? Name { get; init; }
    public string? Image { get; init; }
    public string? Bio { get; init; }
    public string? Location { get; init; }
    public string? Phone { get; init; }
    public string? Website { get; init; }
    public string? LinkedIn { get; init; }
    public string? Twitter { get; init; }
    public UserRole Role { get; init; }
    public UserType UserType { get; init; }
    public bool IsVerified { get; init; }
    public int TotalXP { get; init; }
    public int Level { get; init; }
    public UserTier Tier { get; init; }
    public decimal TrustScore { get; init; }
    public VerificationLevel VerificationLevel { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

/// <summary>Fields the public profile page already shows; no contact, role or trust data.</summary>
public record UserPublicProfileDto
{
    public string Id { get; init; } = null!;
    public string? Name { get; init; }
    public string? Image { get; init; }
    public string? Bio { get; init; }
    public UserType UserType { get; init; }
    public int Level { get; init; }
    public int TotalXP { get; init; }
    public VerificationLevel VerificationLevel { get; init; }
    public DateTime CreatedAt { get; init; }

    public static UserPublicProfileDto From(UserDto user) => new()
    {
        Id = user.Id,
        Name = user.Name,
        Image = user.Image,
        Bio = user.Bio,
        UserType = user.UserType,
        Level = user.Level,
        TotalXP = user.TotalXP,
        VerificationLevel = user.VerificationLevel,
        CreatedAt = user.CreatedAt
    };
}

public record CreateUserDto
{
    public required string Email { get; init; }
    public string? Name { get; init; }
    public UserRole Role { get; init; } = UserRole.INDIVIDUAL;
    public UserType UserType { get; init; } = UserType.INNOVATOR;
}

public record UpdateUserDto
{
    public string? Name { get; init; }
    public string? Bio { get; init; }
    public string? Location { get; init; }
    public string? Phone { get; init; }
    public string? Website { get; init; }
    public string? LinkedIn { get; init; }
    public string? Twitter { get; init; }
    public string? Image { get; init; }
}

public record AdminUpdateUserRoleDto
{
    public required UserRole Role { get; init; }
}

public record AdminUpdateUserTypeDto
{
    public required UserType UserType { get; init; }
}

public record AdminUpdateVerificationLevelDto
{
    public required VerificationLevel VerificationLevel { get; init; }
}

public record UserSkillDto
{
    public string Id { get; init; } = string.Empty;
    public string UserId { get; init; } = string.Empty;
    public string Skill { get; init; } = null!;
    public int Level { get; init; }
    /// <summary>The taxonomy skill this is, when it is linked to one.</summary>
    public string? SkillSlug { get; init; }
}

public record CreateUserSkillDto
{
    /// <summary>Owner id; bound from the route by the controller, never from the request body.</summary>
    [JsonIgnore]
    public string UserId { get; init; } = string.Empty;
    public required string Skill { get; init; }
    /// <summary>A taxonomy skill chosen in the picker; when set it wins over the typed <see cref="Skill"/> text.</summary>
    public string? SkillSlug { get; init; }
    public int Level { get; init; } = 1;
}

public record UpdateUserSkillDto
{
    public int? Level { get; init; }
}

public record UserExperienceDto
{
    public string Id { get; init; } = string.Empty;
    public string UserId { get; init; } = string.Empty;
    public string Title { get; init; } = null!;
    public string Company { get; init; } = null!;
    public string? Description { get; init; }
    public DateTime StartDate { get; init; }
    public DateTime? EndDate { get; init; }
    public bool IsCurrent { get; init; }
}

public record CreateUserExperienceDto
{
    /// <summary>Owner id; bound from the route by the controller, never from the request body.</summary>
    [JsonIgnore]
    public string UserId { get; init; } = string.Empty;
    public required string Title { get; init; }
    public required string Company { get; init; }
    public string? Description { get; init; }
    public required DateTime StartDate { get; init; }
    public DateTime? EndDate { get; init; }
    public bool IsCurrent { get; init; }
}

public record UpdateUserExperienceDto
{
    public string? Title { get; init; }
    public string? Company { get; init; }
    public string? Description { get; init; }
    public DateTime? StartDate { get; init; }
    public DateTime? EndDate { get; init; }
    public bool? IsCurrent { get; init; }
}

public record AccountDto
{
    public string Id { get; init; } = string.Empty;
    public string UserId { get; init; } = string.Empty;
    public string Type { get; init; } = null!;
    public string Provider { get; init; } = null!;
    public string ProviderAccountId { get; init; } = null!;
}

public record SessionDto
{
    public string Id { get; init; } = string.Empty;
    public string SessionToken { get; init; } = null!;
    public string UserId { get; init; } = string.Empty;
    public DateTime Expires { get; init; }
}

public record VerificationTokenDto
{
    public string Identifier { get; init; } = null!;
    public string Token { get; init; } = null!;
    public DateTime Expires { get; init; }
}
