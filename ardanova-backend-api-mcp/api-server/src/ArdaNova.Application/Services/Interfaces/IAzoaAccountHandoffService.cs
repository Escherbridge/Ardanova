namespace ArdaNova.Application.Services.Interfaces;

using ArdaNova.Application.Common.Results;

public sealed record AccountHandoff(string RequestId, string TargetUserId, string Ownership, string Status,
    DateTimeOffset ExpiresAt, string Delivery);

/// <summary>Whether a begin would pass the member's own setup checks; <paramref name="SetupStep"/> names the missing step (email or account) when not.
/// <paramref name="Available"/> is false when this deployment cannot deliver a handoff to the member at all, so the page offers no path.</summary>
public sealed record AccountHandoffEligibility(bool Eligible, string? SetupStep, bool Available = true)
{
    public const string EmailStep = "email";
    public const string AccountStep = "account";
}

public interface IAzoaAccountHandoffService
{
    Task<Result<AccountHandoffEligibility>> GetEligibilityAsync(string userId, CancellationToken ct = default);
    Task<Result<AccountHandoff>> BeginAsync(string userId, string? requestId, CancellationToken ct = default);
    Task<Result<AccountHandoff>> ReadAsync(string userId, string requestId, CancellationToken ct = default);
}

public interface IAzoaAccountHandoffGateway
{
    Task<Result<AccountHandoff>> BeginHandoffAsync(string externalSubject, string email, string returnUrl, string? requestId, CancellationToken ct);
    Task<Result<AccountHandoff>> ReadHandoffAsync(string externalSubject, string requestId, CancellationToken ct);
}
