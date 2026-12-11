namespace ArdaNova.Infrastructure.Notifications;

using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

public sealed record WebPushPayload(string Title, string Body, string? Url = null, string? Tag = null);

public sealed record WebPushSendResult(bool Succeeded, int? StatusCode, bool Expired, string? Error = null);

public sealed record VapidCredentials(string PublicKey, string PrivateKey, string Subject);

/// <summary>
/// Zero-dependency .NET implementation of RFC 8291 (<c>aes128gcm</c>) Web Push encryption
/// and RFC 8292 ES256 VAPID authentication, interoperable with browser PushManagers and Wave 80A.
/// </summary>
public sealed class WebPushDeliveryService
{
    private const int RecordSize = 4096;
    private const int VapidTtlSeconds = 12 * 60 * 60;
    private static readonly byte[] WebPushInfoPrefix = "WebPush: info\0"u8.ToArray();
    private static readonly byte[] Aes128GcmInfo = "Content-Encoding: aes128gcm\0"u8.ToArray();
    private static readonly byte[] NonceInfo = "Content-Encoding: nonce\0"u8.ToArray();

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly VapidCredentials? _credentials;

    public WebPushDeliveryService(
        HttpClient httpClient,
        IConfiguration configuration,
        TimeProvider timeProvider)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider;
        _credentials = ReadCredentials(configuration);
    }

    internal WebPushDeliveryService(
        HttpClient httpClient,
        VapidCredentials? credentials,
        TimeProvider timeProvider)
    {
        _httpClient = httpClient;
        _credentials = credentials;
        _timeProvider = timeProvider;
    }

    public bool IsConfigured => _credentials is not null;

    /// <summary>Builds a signed RFC 8292 <c>Authorization: vapid t=..., k=...</c> header value.</summary>
    public static string BuildVapidAuthorizationHeader(
        Uri endpoint,
        VapidCredentials credentials,
        long nowSeconds)
    {
        var pubBytes = DecodeUncompressedP256Point(credentials.PublicKey);
        var privBytes = WebhookSecretProtector.DecodeBase64Url(credentials.PrivateKey, 32);

        var ecParams = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint
            {
                X = pubBytes[1..33],
                Y = pubBytes[33..65],
            },
            D = privBytes,
        };

        var audience = $"{endpoint.Scheme}://{endpoint.Authority}";
        var headerJson = JsonSerializer.SerializeToUtf8Bytes(new { typ = "JWT", alg = "ES256" });
        var payloadJson = JsonSerializer.SerializeToUtf8Bytes(new
        {
            aud = audience,
            exp = nowSeconds + VapidTtlSeconds,
            sub = credentials.Subject,
        });

        var signingInput = $"{WebhookSecretProtector.EncodeBase64Url(headerJson)}.{WebhookSecretProtector.EncodeBase64Url(payloadJson)}";
        using var ecdsa = ECDsa.Create(ecParams);
        var signature = ecdsa.SignData(
            Encoding.UTF8.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        var jwt = $"{signingInput}.{WebhookSecretProtector.EncodeBase64Url(signature)}";
        return $"vapid t={jwt}, k={credentials.PublicKey.Trim()}";
    }

    /// <summary>Encrypts <paramref name="payloadText"/> into a single RFC 8291 / RFC 8188 <c>aes128gcm</c> content-coding record.</summary>
    public static byte[] EncryptPayload(
        string payloadText,
        string uaPublicKeyB64Url,
        string authSecretB64Url)
    {
        var uaPublicBytes = DecodeUncompressedP256Point(uaPublicKeyB64Url);
        var authSecret = WebhookSecretProtector.DecodeBase64Url(authSecretB64Url, 16);

        var payloadBytes = Encoding.UTF8.GetBytes(payloadText);
        if (payloadBytes.Length > RecordSize - 18)
            throw new InvalidOperationException("Push payload exceeds maximum single-record length.");

        using var uaEcdh = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint
            {
                X = uaPublicBytes[1..33],
                Y = uaPublicBytes[33..65],
            },
        });
        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var asParams = ephemeral.ExportParameters(includePrivateParameters: false);
        var asPublicBytes = new byte[65];
        asPublicBytes[0] = 0x04;
        PadCoordinate(asParams.Q.X!, asPublicBytes.AsSpan(1, 32));
        PadCoordinate(asParams.Q.Y!, asPublicBytes.AsSpan(33, 32));

        var sharedSecret = ephemeral.DeriveRawSecretAgreement(uaEcdh.PublicKey);

        var keyInfo = new byte[WebPushInfoPrefix.Length + uaPublicBytes.Length + asPublicBytes.Length];
        WebPushInfoPrefix.CopyTo(keyInfo, 0);
        uaPublicBytes.CopyTo(keyInfo, WebPushInfoPrefix.Length);
        asPublicBytes.CopyTo(keyInfo, WebPushInfoPrefix.Length + uaPublicBytes.Length);

        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, 32, authSecret, keyInfo);
        var salt = RandomNumberGenerator.GetBytes(16);
        var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, Aes128GcmInfo);
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, NonceInfo);

        var plaintext = new byte[payloadBytes.Length + 1];
        payloadBytes.CopyTo(plaintext, 0);
        plaintext[^1] = 0x02;

        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(cek, 16);
        aes.Encrypt(nonce, plaintext, ciphertext, tag);

        var output = new byte[21 + asPublicBytes.Length + ciphertext.Length + tag.Length];
        salt.CopyTo(output, 0);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(16, 4), RecordSize);
        output[20] = (byte)asPublicBytes.Length;
        asPublicBytes.CopyTo(output, 21);
        var bodyOffset = 21 + asPublicBytes.Length;
        ciphertext.CopyTo(output, bodyOffset);
        tag.CopyTo(output, bodyOffset + ciphertext.Length);

        return output;
    }

    public async Task<WebPushSendResult> SendAsync(
        string endpoint,
        string p256dh,
        string auth,
        WebPushPayload payload,
        Func<string, CancellationToken, Task<System.Net.IPAddress[]>>? dnsResolver = null,
        CancellationToken ct = default)
    {
        if (_credentials is null)
            return new WebPushSendResult(false, null, false, "VAPID credentials are not configured.");

        Uri destination;
        try
        {
            (destination, _) = await NotificationSsrfGuard.ValidateDestinationAsync(
                endpoint,
                enforcePushAllowlist: true,
                dnsResolver,
                ct);
        }
        catch (InvalidOperationException ex)
        {
            var transientDns = ex.Message.Contains("DNS lookup", StringComparison.Ordinal)
                || ex.Message.Contains("could not be resolved", StringComparison.Ordinal);
            return new WebPushSendResult(false, null, Expired: !transientDns, ex.Message);
        }

        byte[] body;
        string vapidHeader;
        try
        {
            var payloadJson = JsonSerializer.Serialize(new
            {
                title = payload.Title,
                body = payload.Body,
                url = string.IsNullOrWhiteSpace(payload.Url) ? "/" : payload.Url,
                tag = payload.Tag,
            });
            body = EncryptPayload(payloadJson, p256dh, auth);
            vapidHeader = BuildVapidAuthorizationHeader(
                destination,
                _credentials,
                _timeProvider.GetUtcNow().ToUnixTimeSeconds());
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or CryptographicException)
        {
            var corruptedSubscriptionKeys = ex is FormatException or CryptographicException;
            var errorMessage = corruptedSubscriptionKeys
                ? "Subscription push encryption keys are invalid."
                : "Web Push request preparation failed.";
            return new WebPushSendResult(false, null, Expired: corruptedSubscriptionKeys, errorMessage);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, destination);
        request.Headers.TryAddWithoutValidation("Authorization", vapidHeader);
        request.Headers.TryAddWithoutValidation("TTL", "86400");
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Content.Headers.ContentEncoding.Add("aes128gcm");

        try
        {
            using var response = await _httpClient.SendAsync(request, ct);
            var status = (int)response.StatusCode;
            if (status is >= 200 and < 300)
                return new WebPushSendResult(true, status, false);

            var expired = status is 404 or 410;
            return new WebPushSendResult(false, status, expired, $"Push service returned HTTP {status}.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return new WebPushSendResult(false, null, false, "Push transport failed or timed out.");
        }
    }

    internal static VapidCredentials? ReadCredentials(IConfiguration configuration)
    {
        static string? Read(IConfiguration cfg, string env, string path)
        {
            var raw = cfg[env];
            if (string.IsNullOrWhiteSpace(raw))
                raw = cfg[path];
            if (string.IsNullOrWhiteSpace(raw))
                raw = Environment.GetEnvironmentVariable(env);
            return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        }

        var publicKey = Read(configuration, "WEB_PUSH_VAPID_PUBLIC_KEY", "WebPush:VapidPublicKey");
        var privateKey = Read(configuration, "WEB_PUSH_VAPID_PRIVATE_KEY", "WebPush:VapidPrivateKey");
        var subject = Read(configuration, "WEB_PUSH_VAPID_SUBJECT", "WebPush:VapidSubject");
        if (publicKey is null || privateKey is null || subject is null)
            return null;

        if (subject.Any(char.IsControl)
            || (!subject.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                && !subject.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        try
        {
            DecodeUncompressedP256Point(publicKey);
            WebhookSecretProtector.DecodeBase64Url(privateKey, 32);
            return new VapidCredentials(publicKey, privateKey, subject);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static byte[] DecodeUncompressedP256Point(string base64Url)
    {
        var bytes = WebhookSecretProtector.DecodeBase64Url(base64Url, 65);
        if (bytes[0] != 0x04)
            throw new FormatException("P-256 public key must be uncompressed (0x04 prefix).");
        return bytes;
    }

    private static void PadCoordinate(ReadOnlySpan<byte> coordinate, Span<byte> destination)
    {
        destination.Clear();
        if (coordinate.Length > 32)
            throw new InvalidOperationException("Unexpected P-256 coordinate length.");
        coordinate.CopyTo(destination[(32 - coordinate.Length)..]);
    }
}
