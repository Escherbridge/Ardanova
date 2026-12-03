namespace ArdaNova.Application.Services.Implementations;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Settings;
using ArdaNova.Domain.Models.Entities;
using Microsoft.Extensions.Configuration;

/// <summary>Whether an account handoff is offered to a member: open, closed, or not knowable right now (see Implementations/AGENTS.md section Handoff availability).</summary>
internal enum HandoffOffer { Open, Closed, Unknown }

internal static class HandoffAvailability
{
    public const string DeliveryKey = "Azoa:ClaimInvites:Delivery";
    public const string OperatorStubPrefixesKey = "Azoa:ClaimInvites:OperatorStubSubjectPrefixes";
    public const string Unavailable = "Account handoff is not available on this deployment.";
    public const string CouldNotCheck = "We could not check account setup just now. Try again shortly.";

    // Same fail-closed parse as MoneySwitches: only a literal true switches the handoff on.
    public static bool Enabled(IConfiguration configuration)
        => bool.TryParse(configuration["Azoa:ClaimInvites:Enabled"], out var on) && on;

    private static IEnumerable<string> ConfiguredPrefixes(IConfiguration configuration)
        => configuration.GetSection(OperatorStubPrefixesKey).GetChildren()
            .Select(child => child.Value)
            .Where(prefix => !string.IsNullOrWhiteSpace(prefix))
            .Select(prefix => prefix!);

    /// <summary>Entries too short to be a QA prefix (a one-letter prefix would match every real member id); ignored.</summary>
    public static int RejectedPrefixCount(IConfiguration configuration)
        => configuration.GetSection(OperatorStubPrefixesKey).GetChildren().Count(
            child => child.Value is not { } prefix || prefix.Length < DirectoryOptions.MinimumPrefixLength);

    // QA only: subjects with a listed id prefix may use the node's operator_stub delivery (nothing is sent; the uxqa adapter reads it).
    public static bool IsOperatorStubSubject(IConfiguration configuration, string userId)
        => ConfiguredPrefixes(configuration)
            .Where(prefix => prefix.Length >= DirectoryOptions.MinimumPrefixLength)
            .Any(prefix => userId.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>The operator's declaration: switch on, and the node emails members (only "email" is a delivery the gateway accepts), or a QA subject.</summary>
    public static bool Declared(IConfiguration configuration, string userId)
        => Enabled(configuration)
           && (configuration[DeliveryKey] == "email" || IsOperatorStubSubject(configuration, userId));

    /// <summary>Declared, or a claimed member whose permission lapsed (they can try to renew while the switch is on; the node's answer still decides).</summary>
    public static async Task<HandoffOffer> OfferAsync(
        IConfiguration configuration, IAzoaCustodialAccountGateway custody, User user, CancellationToken ct)
    {
        if (Declared(configuration, user.id)) return HandoffOffer.Open;
        if (!Enabled(configuration)) return HandoffOffer.Closed;
        return await ConsentLapsedAsync(configuration, custody, user, ct);
    }

    private static async Task<HandoffOffer> ConsentLapsedAsync(
        IConfiguration configuration, IAzoaCustodialAccountGateway custody, User user, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(user.azoaAvatarId)) return HandoffOffer.Closed;
        var binding = AzoaCustodialAccountService.BindingFor(configuration["Azoa:TenantId"], user.id);
        if (binding is null) return HandoffOffer.Closed;
        var read = await custody.GetStatusAsync(binding, ct);
        // A node that cannot answer is "try again", never "not available".
        if (read is null || (read.IsFailure && read.Type != ResultType.NotFound)) return HandoffOffer.Unknown;
        if (read.IsFailure || read.Value is not { } status) return HandoffOffer.Closed;
        var lapsed = status.Ownership == "claimed"
            && (status.Consent != "granted"
                || (status.ConsentExpiresAt is { } expires && expires <= DateTimeOffset.UtcNow));
        return lapsed ? HandoffOffer.Open : HandoffOffer.Closed;
    }
}
