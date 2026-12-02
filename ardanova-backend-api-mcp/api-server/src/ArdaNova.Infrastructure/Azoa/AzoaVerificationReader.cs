namespace ArdaNova.Infrastructure.Azoa;

using System.Text.Json;
using ArdaNova.Application.Services.Interfaces;

/// <summary>
/// Tolerant reader for the node's verification provenance (Azoa/AGENTS.md section Verification provenance).
/// Absent means "no verdict"; anything present that is not exactly the documented shape is refused, never defaulted.
/// </summary>
internal static class AzoaVerificationReader
{
    private static readonly string[] IdentityStatuses = ["APPROVED", "PENDING", "REJECTED", "UNDER_REVIEW", "UNVERIFIED"];

    /// <summary>True with a null verdict when the block is absent or null; false when it is present and not readable.</summary>
    public static bool TryParseIdentity(JsonElement? element, out AzoaVerification? verification)
    {
        verification = null;
        if (element is not { } block || block.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return true;
        if (block.ValueKind != JsonValueKind.Object
            || !TryString(block, "status", required: true, out var status) || !IdentityStatuses.Contains(status)
            || !TrySource(block, out var source)
            || !TryString(block, "level", required: false, out var level)
            || !TryDate(block, "verifiedAt", out var verifiedAt)
            || !TryDate(block, "expiresAt", out var expiresAt)
            || !TryFlag(block, "attestedInTestPosture", out var attested))
            return false;

        verification = new AzoaVerification(status!, level, source, verifiedAt, expiresAt, attested);
        return true;
    }

    /// <summary>The business verdict, or null when the body is not exactly readable (the source is required here).</summary>
    public static AzoaBusinessVerification? ParseBusiness(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object
            || !TryString(body, "status", required: true, out var status)
            || !TryRequiredFlag(body, "verified", out var verified)
            || !TrySource(body, out var source)
            || !TryDate(body, "expiresAt", out var expiresAt)
            || !TryDate(body, "reviewedAt", out var reviewedAt)
            || !TryFlag(body, "attestedInTestPosture", out var attested))
            return null;

        return new AzoaBusinessVerification(status!, verified, source, attested, expiresAt, reviewedAt);
    }

    private static bool TrySource(JsonElement block, out AzoaVerificationSource source)
    {
        source = default;
        if (!TryString(block, "source", required: true, out var word))
            return false;
        switch (word)
        {
            case "vendor": source = AzoaVerificationSource.Vendor; return true;
            case "operator-attested": source = AzoaVerificationSource.OperatorAttested; return true;
            default: return false;
        }
    }

    private static bool TryString(JsonElement block, string name, bool required, out string? value)
    {
        value = null;
        if (!TryGet(block, name, out var element) || element.ValueKind == JsonValueKind.Null)
            return !required;
        if (element.ValueKind != JsonValueKind.String)
            return false;
        value = element.GetString();
        return !string.IsNullOrWhiteSpace(value) || !required;
    }

    private static bool TryDate(JsonElement block, string name, out DateTimeOffset? value)
    {
        value = null;
        if (!TryGet(block, name, out var element) || element.ValueKind == JsonValueKind.Null)
            return true;
        if (element.ValueKind != JsonValueKind.String || !element.TryGetDateTimeOffset(out var parsed))
            return false;
        value = parsed;
        return true;
    }

    // Optional flag: absent or null reads as false (the deny side); present and not a boolean is unreadable.
    private static bool TryFlag(JsonElement block, string name, out bool value)
    {
        value = false;
        if (!TryGet(block, name, out var element) || element.ValueKind == JsonValueKind.Null)
            return true;
        if (element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return false;
        value = element.GetBoolean();
        return true;
    }

    private static bool TryRequiredFlag(JsonElement block, string name, out bool value)
    {
        value = false;
        if (!TryGet(block, name, out var element) || element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return false;
        value = element.GetBoolean();
        return true;
    }

    private static bool TryGet(JsonElement block, string name, out JsonElement element)
    {
        foreach (var property in block.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                element = property.Value;
                return true;
            }
        }

        element = default;
        return false;
    }
}
