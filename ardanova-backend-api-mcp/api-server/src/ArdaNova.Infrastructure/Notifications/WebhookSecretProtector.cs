namespace ArdaNova.Infrastructure.Notifications;

using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

/// <summary>
/// Cross-language HKDF-SHA256 + AES-256-GCM envelope protector and HMAC-SHA256 webhook signer.
/// Matches <c>ardanova-client/src/server/notifications/webhook-dispatcher.ts</c> byte-for-byte.
/// </summary>
public sealed class WebhookSecretProtector
{
    private const string EnvelopeVersion = "v1";
    private static readonly byte[] HkdfSalt = "ardanova-webhook-secret-v1"u8.ToArray();
    private static readonly byte[] HkdfInfo = "aes-256-gcm"u8.ToArray();

    private readonly byte[]? _derivedKey;

    public WebhookSecretProtector(IConfiguration configuration)
        : this(ResolveMasterSecret(configuration))
    {
    }

    internal WebhookSecretProtector(string? masterSecret)
    {
        var trimmed = masterSecret?.Trim();
        if (!string.IsNullOrEmpty(trimmed) && Encoding.UTF8.GetByteCount(trimmed) >= 32)
        {
            _derivedKey = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                Encoding.UTF8.GetBytes(trimmed),
                outputLength: 32,
                salt: HkdfSalt,
                info: HkdfInfo);
        }
    }

    public bool IsConfigured => _derivedKey is not null;

    /// <summary>
    /// Encrypts a plaintext signing secret into <c>v1.&lt;b64u(iv12)&gt;.&lt;b64u(ct)&gt;.&lt;b64u(tag16)&gt;</c>
    /// bound to AAD <c>${ownerUserId}:${scopeId}</c>.
    /// </summary>
    public string Protect(string plaintextSecret, string ownerUserId, string scopeId, byte[]? ivOverride = null)
    {
        var key = _derivedKey ?? throw new InvalidOperationException(
            "WEBHOOK_SECRET_KEY or AUTH_SECRET (>= 32 bytes) is required to protect webhook secrets.");

        var iv = ivOverride ?? RandomNumberGenerator.GetBytes(12);
        if (iv.Length != 12)
            throw new ArgumentException("Webhook encryption IV must be 12 bytes.", nameof(ivOverride));

        var plaintext = Encoding.UTF8.GetBytes(plaintextSecret);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        var aad = Encoding.UTF8.GetBytes($"{ownerUserId}:{scopeId}");

        using var aes = new AesGcm(key, tagSizeInBytes: 16);
        aes.Encrypt(iv, plaintext, ciphertext, tag, aad);

        return $"{EnvelopeVersion}.{EncodeBase64Url(iv)}.{EncodeBase64Url(ciphertext)}.{EncodeBase64Url(tag)}";
    }

    /// <summary>
    /// Decrypts a <c>v1.</c> webhook secret envelope bound to AAD <c>${ownerUserId}:${scopeId}</c>.
    /// </summary>
    public string Unprotect(string envelope, string ownerUserId, string scopeId)
    {
        var key = _derivedKey ?? throw new InvalidOperationException(
            "WEBHOOK_SECRET_KEY or AUTH_SECRET (>= 32 bytes) is required to decrypt webhook secrets.");

        var parts = envelope.Split('.');
        if (parts.Length != 4 || parts[0] != EnvelopeVersion)
            throw new InvalidOperationException("Unsupported encrypted webhook secret format.");

        var iv = DecodeBase64Url(parts[1], expectedLength: 12);
        var ciphertext = DecodeBase64Url(parts[2]);
        var tag = DecodeBase64Url(parts[3], expectedLength: 16);

        var plaintext = new byte[ciphertext.Length];
        var aad = Encoding.UTF8.GetBytes($"{ownerUserId}:{scopeId}");

        using var aes = new AesGcm(key, tagSizeInBytes: 16);
        aes.Decrypt(iv, ciphertext, tag, plaintext, aad);

        return Encoding.UTF8.GetString(plaintext);
    }

    /// <summary>Computes <c>t=&lt;unixSeconds&gt;,v1=&lt;hex(HMAC-SHA256(secret, "&lt;unixSeconds&gt;.&lt;rawBody&gt;"))&gt;</c>.</summary>
    public static string SignPayload(string signingSecret, string rawBody, long timestampSeconds)
    {
        var signedMessage = Encoding.UTF8.GetBytes($"{timestampSeconds}.{rawBody}");
        var secretBytes = Encoding.UTF8.GetBytes(signingSecret);
        var digest = HMACSHA256.HashData(secretBytes, signedMessage);
        return $"t={timestampSeconds},v1={Convert.ToHexStringLower(digest)}";
    }

    internal static string? ResolveMasterSecret(IConfiguration configuration)
    {
        static string? NonBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        return NonBlank(configuration["WEBHOOK_SECRET_KEY"])
            ?? NonBlank(configuration["WebhookSigning:SecretKey"])
            ?? NonBlank(configuration["AUTH_SECRET"])
            ?? NonBlank(configuration["Auth:Secret"])
            ?? NonBlank(Environment.GetEnvironmentVariable("WEBHOOK_SECRET_KEY"))
            ?? NonBlank(Environment.GetEnvironmentVariable("AUTH_SECRET"));
    }

    internal static string EncodeBase64Url(ReadOnlySpan<byte> bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] DecodeBase64Url(string input, int? expectedLength = null)
    {
        var trimmed = input.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new FormatException("Empty base64url segment.");

        foreach (var ch in trimmed)
        {
            var valid = char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '=';
            if (!valid)
                throw new FormatException("Invalid base64url character.");
        }

        var normalized = trimmed.TrimEnd('=').Replace('-', '+').Replace('_', '/');
        normalized += (normalized.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            0 => "",
            _ => throw new FormatException("Invalid base64url padding."),
        };

        var decoded = Convert.FromBase64String(normalized);
        if (expectedLength.HasValue && decoded.Length != expectedLength.Value)
            throw new FormatException($"Expected {expectedLength.Value} decoded bytes, got {decoded.Length}.");

        return decoded;
    }
}
