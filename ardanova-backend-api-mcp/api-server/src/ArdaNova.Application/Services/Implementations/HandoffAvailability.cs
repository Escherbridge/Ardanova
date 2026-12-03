namespace ArdaNova.Application.Services.Implementations;

using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using Microsoft.Extensions.Configuration;

/// <summary>Whether an account handoff can actually reach a member; see Implementations/AGENTS.md section Handoff availability.</summary>
internal static class HandoffAvailability
{
    public const string DeliveryKey = "Azoa:ClaimInvites:Delivery";
    public const string OperatorStubPrefixesKey = "Azoa:ClaimInvites:OperatorStubSubjectPrefixes";
    public const string Unavailable = "Account handoff is not available on this deployment.";

    // Same fail-closed parse as MoneySwitches: only a literal true switches the handoff on.
    public static bool Enabled(IConfiguration configuration)
        => bool.TryParse(configuration["Azoa:ClaimInvites:Enabled"], out var on) && on;

    // QA only: subjects with a listed id prefix may use the node's operator_stub delivery (nothing is sent; the uxqa adapter reads it).
    public static bool IsOperatorStubSubject(IConfiguration configuration, string userId)
        => configuration.GetSection(OperatorStubPrefixesKey).GetChildren()
            .Select(child => child.Value)
            .Any(prefix => !string.IsNullOrWhiteSpace(prefix) && userId.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>The operator's declaration: switch on, and the node emails members (only "email" is a delivery the gateway accepts), or a QA subject.</summary>
    public static bool Declared(IConfiguration configuration, string userId)
        => Enabled(configuration)
           && (configuration[DeliveryKey] == "email" || IsOperatorStubSubject(configuration, userId));

    /// <summary>Declared, or a claimed member whose permission lapsed: they can always try to renew while the switch is on.</summary>
    public static async Task<bool> AvailableAsync(
        IConfiguration configuration, IAzoaCustodialAccountGateway custody, User user, CancellationToken ct)
    {
        if (Declared(configuration, user.id)) return true;
        return Enabled(configuration) && await ConsentLapsedAsync(configuration, custody, user, ct);
    }

    private static async Task<bool> ConsentLapsedAsync(
        IConfiguration configuration, IAzoaCustodialAccountGateway custody, User user, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(user.azoaAvatarId)) return false;
        var binding = AzoaCustodialAccountService.BindingFor(configuration["Azoa:TenantId"], user.id);
        if (binding is null) return false;
        var read = await custody.GetStatusAsync(binding, ct);
        if (read is null || read.IsFailure || read.Value is not { } status) return false;
        return status.Ownership == "claimed"
            && (status.Consent != "granted"
                || (status.ConsentExpiresAt is { } expires && expires <= DateTimeOffset.UtcNow));
    }
}
