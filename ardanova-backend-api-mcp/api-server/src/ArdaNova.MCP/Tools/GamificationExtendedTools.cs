namespace ArdaNova.MCP.Tools;

using System.ComponentModel;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ModelContextProtocol.Server;

[McpServerToolType]
public class UserStreakTools
{
    private readonly IUserStreakService _streakService;

    public UserStreakTools(IUserStreakService streakService)
    {
        _streakService = streakService;
    }

    [McpServerTool(Name = "streak_get_by_user_id", ReadOnly = true)]
    [Description("Retrieves the streak record for a user")]
    public async Task<UserStreakDto?> GetStreakByUserId(
        [Description("The user ID")] string userId,
        CancellationToken ct = default)
    {
        var result = await _streakService.GetByUserIdAsync(userId, ct);
        return result.IsSuccess ? result.Value : null;
    }
}

[McpServerToolType]
public class ReferralTools
{
    private readonly IReferralService _referralService;

    public ReferralTools(IReferralService referralService)
    {
        _referralService = referralService;
    }

    [McpServerTool(Name = "referral_get_by_id", ReadOnly = true)]
    [Description("Retrieves a referral by its unique identifier")]
    public async Task<ReferralDto?> GetReferralById(
        [Description("The referral ID")] string id,
        CancellationToken ct = default)
    {
        var result = await _referralService.GetByIdAsync(id, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "referral_get_by_referrer", ReadOnly = true)]
    [Description("Retrieves all referrals made by a user")]
    public async Task<IReadOnlyList<ReferralDto>?> GetReferralsByReferrer(
        [Description("The referrer user ID")] string referrerId,
        CancellationToken ct = default)
    {
        var result = await _referralService.GetByReferrerIdAsync(referrerId, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "referral_get_by_code", ReadOnly = true)]
    [Description("Retrieves a referral by its referral code")]
    public async Task<ReferralDto?> GetReferralByCode(
        [Description("The referral code")] string code,
        CancellationToken ct = default)
    {
        var result = await _referralService.GetByCodeAsync(code, ct);
        return result.IsSuccess ? result.Value : null;
    }

}
