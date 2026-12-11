namespace ArdaNova.Infrastructure.Notifications;

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

/// <summary>
/// Best-effort Resend email sender reading <c>RESEND_API_KEY</c> and <c>RESEND_FROM</c>.
/// No-ops gracefully when unconfigured so environments without mail credentials stay healthy.
/// </summary>
public sealed class ResendNotificationEmailService
{
    private const int MaxSubjectLength = 200;
    private static readonly Uri ResendEndpoint = new("https://api.resend.com/emails");

    private readonly HttpClient _httpClient;
    private readonly ILogger<ResendNotificationEmailService> _logger;
    private readonly string? _apiKey;
    private readonly string? _fromAddress;

    public ResendNotificationEmailService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<ResendNotificationEmailService> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        var rawApiKey = ReadNonBlank(configuration, "RESEND_API_KEY", "Resend:ApiKey");
        var rawFrom = ReadNonBlank(configuration, "RESEND_FROM", "Resend:From");
        _apiKey = rawApiKey is not null && !HasControlChars(rawApiKey) ? rawApiKey : null;
        _fromAddress = rawFrom is not null && !HasControlChars(rawFrom) ? rawFrom : null;
    }

    public bool IsConfigured => !string.IsNullOrEmpty(_apiKey) && !string.IsNullOrEmpty(_fromAddress);

    public async Task<bool> SendAsync(
        string recipientEmail,
        string subject,
        string plainTextBody,
        string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        var cleanRecipient = recipientEmail?.Trim();
        if (!IsConfigured || !IsValidRecipient(cleanRecipient))
            return false;

        using var request = new HttpRequestMessage(HttpMethod.Post, ResendEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var trimmedKey = idempotencyKey.Trim();
            if (!HasControlChars(trimmedKey) && trimmedKey.Length <= 256)
                request.Headers.TryAddWithoutValidation("Idempotency-Key", trimmedKey);
        }

        request.Content = JsonContent.Create(new
        {
            from = _fromAddress,
            to = new[] { cleanRecipient! },
            subject = SanitizeSubject(subject),
            text = plainTextBody,
        });

        try
        {
            using var response = await _httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Resend email delivery failed with status {StatusCode} for notification key {IdempotencyKey}.",
                    (int)response.StatusCode,
                    idempotencyKey);
                return false;
            }
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            _logger.LogWarning(ex, "Resend email delivery raised an exception.");
            return false;
        }
    }

    private static string? ReadNonBlank(IConfiguration configuration, string envName, string configPath)
    {
        var raw = configuration[envName];
        if (string.IsNullOrWhiteSpace(raw))
            raw = configuration[configPath];
        if (string.IsNullOrWhiteSpace(raw))
            raw = Environment.GetEnvironmentVariable(envName);
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }

    private static bool HasControlChars(string value)
        => value.Any(char.IsControl);

    private static string SanitizeSubject(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "ArdaNova Notification";

        var cleaned = new string(value.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (cleaned.Length == 0)
            return "ArdaNova Notification";

        return cleaned.Length <= MaxSubjectLength ? cleaned : cleaned[..MaxSubjectLength].TrimEnd();
    }

    private static bool IsValidRecipient(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 320)
            return false;
        if (email.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            return false;

        var parts = email.Split('@');
        return parts.Length == 2
            && parts[0].Length > 0
            && parts[1].Contains('.', StringComparison.Ordinal)
            && !parts[1].StartsWith('.')
            && !parts[1].EndsWith('.');
    }
}
