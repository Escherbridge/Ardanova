namespace ArdaNova.Infrastructure.Notifications;

using System.Net.Http.Headers;
using System.Text;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Processes due <see cref="WebhookDelivery"/> outbox rows with fresh per-item leases,
/// atomic compare-and-set finalization fencing, HMAC-SHA256 signing, and SSRF egress protection.
/// </summary>
public sealed class WebhookDeliveryCycle
{
    public const string WebhookHttpClientName = "NotificationWebhook";
    public const int MaxAttempts = 5;
    public const int MaxPayloadBytes = 256 * 1024;

    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan[] BackoffSchedule =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(10),
        TimeSpan.FromMinutes(30),
    ];

    private readonly ArdaNovaDbContext _dbContext;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly WebhookSecretProtector _secretProtector;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WebhookDeliveryCycle> _logger;

    public WebhookDeliveryCycle(
        ArdaNovaDbContext dbContext,
        IHttpClientFactory httpClientFactory,
        WebhookSecretProtector secretProtector,
        TimeProvider timeProvider,
        ILogger<WebhookDeliveryCycle> logger)
    {
        _dbContext = dbContext;
        _httpClientFactory = httpClientFactory;
        _secretProtector = secretProtector;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<int> ProcessDueDeliveriesAsync(
        int batchSize = 25,
        Func<string, CancellationToken, Task<System.Net.IPAddress[]>>? dnsResolver = null,
        CancellationToken ct = default)
    {
        if (!_secretProtector.IsConfigured)
            return 0;

        var scanNow = QuantizeMs(_timeProvider.GetUtcNow().UtcDateTime);
        var dueIds = await _dbContext.WebhookDeliveries
            .AsNoTracking()
            .Where(d => (d.status == "PENDING"
                    || d.status == "FAILED"
                    || (d.status == "PROCESSING" && d.nextAttemptAt != null && d.nextAttemptAt <= scanNow))
                && (d.nextAttemptAt == null || d.nextAttemptAt <= scanNow))
            .OrderBy(d => d.nextAttemptAt ?? d.createdAt)
            .Take(batchSize)
            .Select(d => d.id)
            .ToListAsync(ct);

        if (dueIds.Count == 0)
            return 0;

        var processed = 0;
        foreach (var deliveryId in dueIds)
        {
            var claimNow = QuantizeMs(_timeProvider.GetUtcNow().UtcDateTime);
            var leaseUntil = claimNow.Add(LeaseDuration);

            var claimed = await _dbContext.WebhookDeliveries
                .Where(d => d.id == deliveryId
                    && (d.status == "PENDING"
                        || d.status == "FAILED"
                        || (d.status == "PROCESSING" && d.nextAttemptAt != null && d.nextAttemptAt <= claimNow))
                    && (d.nextAttemptAt == null || d.nextAttemptAt <= claimNow))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.status, "PROCESSING")
                    .SetProperty(d => d.nextAttemptAt, leaseUntil), ct);

            if (claimed == 0)
                continue;

            var delivery = await _dbContext.WebhookDeliveries
                .AsNoTracking()
                .Include(d => d.Subscription)
                .FirstOrDefaultAsync(d => d.id == deliveryId, ct);

            if (delivery is null || delivery.status != "PROCESSING" || delivery.nextAttemptAt != leaseUntil)
                continue;

            await DeliverSingleAsync(delivery, leaseUntil, dnsResolver, ct);
            processed++;
        }

        return processed;
    }

    private async Task DeliverSingleAsync(
        WebhookDelivery delivery,
        DateTime leaseUntil,
        Func<string, CancellationToken, Task<System.Net.IPAddress[]>>? dnsResolver,
        CancellationToken ct)
    {
        var claimedAttemptCount = delivery.attemptCount;
        var now = QuantizeMs(_timeProvider.GetUtcNow().UtcDateTime);
        var subscription = delivery.Subscription;

        if (subscription is null || !subscription.active)
        {
            await FinalizeAsync(
                delivery.id,
                claimedAttemptCount,
                leaseUntil,
                claimedAttemptCount,
                "DEAD_LETTER",
                lastHttpStatus: null,
                lastError: "Webhook subscription is inactive or removed.",
                deliveredAt: null,
                nextAttemptAt: null,
                ct);
            return;
        }

        if (Encoding.UTF8.GetByteCount(delivery.payloadJson) > MaxPayloadBytes)
        {
            await FinalizeFailureAsync(
                delivery.id,
                claimedAttemptCount,
                leaseUntil,
                statusCode: null,
                error: "Webhook payload exceeds 256 KiB limit.",
                utcNow: now,
                forceDeadLetter: true,
                ct);
            return;
        }

        string signingSecret;
        try
        {
            signingSecret = _secretProtector.Unprotect(
                subscription.signingSecretEnc,
                subscription.ownerUserId,
                subscription.scopeId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to decrypt signing secret for webhook {SubscriptionId}.", subscription.id);
            await FinalizeFailureAsync(
                delivery.id,
                claimedAttemptCount,
                leaseUntil,
                statusCode: null,
                error: "Unable to decrypt webhook signing secret.",
                utcNow: now,
                forceDeadLetter: true,
                ct);
            return;
        }

        Uri destination;
        try
        {
            (destination, _) = await NotificationSsrfGuard.ValidateDestinationAsync(
                subscription.targetUrl,
                enforcePushAllowlist: false,
                dnsResolver,
                ct);
        }
        catch (InvalidOperationException ex)
        {
            await FinalizeFailureAsync(
                delivery.id,
                claimedAttemptCount,
                leaseUntil,
                statusCode: null,
                error: ex.Message,
                utcNow: now,
                forceDeadLetter: false,
                ct);
            return;
        }

        var signTime = _timeProvider.GetUtcNow().ToUnixTimeSeconds();
        var signature = WebhookSecretProtector.SignPayload(signingSecret, delivery.payloadJson, signTime);

        using var request = new HttpRequestMessage(HttpMethod.Post, destination);
        request.Headers.TryAddWithoutValidation("X-ArdaNova-Event", delivery.eventType);
        request.Headers.TryAddWithoutValidation("X-ArdaNova-Delivery", delivery.id);
        request.Headers.TryAddWithoutValidation("X-ArdaNova-Signature", signature);
        request.Content = new StringContent(delivery.payloadJson, Encoding.UTF8, "application/json");
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        try
        {
            var client = _httpClientFactory.CreateClient(WebhookHttpClientName);
            using var response = await client.SendAsync(request, ct);
            var statusCode = (int)response.StatusCode;
            var finishedAt = QuantizeMs(_timeProvider.GetUtcNow().UtcDateTime);

            if (statusCode is >= 200 and < 300)
            {
                await FinalizeAsync(
                    delivery.id,
                    claimedAttemptCount,
                    leaseUntil,
                    claimedAttemptCount + 1,
                    "DELIVERED",
                    lastHttpStatus: statusCode,
                    lastError: null,
                    deliveredAt: finishedAt,
                    nextAttemptAt: null,
                    ct);
            }
            else
            {
                await FinalizeFailureAsync(
                    delivery.id,
                    claimedAttemptCount,
                    leaseUntil,
                    statusCode,
                    $"Destination returned HTTP {statusCode}.",
                    finishedAt,
                    forceDeadLetter: false,
                    ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            await FinalizeFailureAsync(
                delivery.id,
                claimedAttemptCount,
                leaseUntil,
                statusCode: null,
                error: "Network delivery failed or timed out.",
                QuantizeMs(_timeProvider.GetUtcNow().UtcDateTime),
                forceDeadLetter: false,
                ct);
        }
    }

    private Task FinalizeFailureAsync(
        string deliveryId,
        int claimedAttemptCount,
        DateTime leaseUntil,
        int? statusCode,
        string error,
        DateTime utcNow,
        bool forceDeadLetter,
        CancellationToken ct)
    {
        var nextAttemptCount = claimedAttemptCount + 1;
        var boundedError = error.Length > 512 ? error[..512] : error;
        var deadLetter = forceDeadLetter || nextAttemptCount >= MaxAttempts;
        var nextStatus = deadLetter ? "DEAD_LETTER" : "FAILED";
        DateTime? nextAttemptAt = deadLetter
            ? null
            : utcNow.Add(BackoffSchedule[Math.Clamp(nextAttemptCount - 1, 0, BackoffSchedule.Length - 1)]);

        return FinalizeAsync(
            deliveryId,
            claimedAttemptCount,
            leaseUntil,
            nextAttemptCount,
            nextStatus,
            statusCode,
            boundedError,
            deliveredAt: null,
            nextAttemptAt,
            ct);
    }

    private Task<int> FinalizeAsync(
        string deliveryId,
        int claimedAttemptCount,
        DateTime leaseUntil,
        int newAttemptCount,
        string newStatus,
        int? lastHttpStatus,
        string? lastError,
        DateTime? deliveredAt,
        DateTime? nextAttemptAt,
        CancellationToken ct)
    {
        return _dbContext.WebhookDeliveries
            .Where(d => d.id == deliveryId
                && d.status == "PROCESSING"
                && d.attemptCount == claimedAttemptCount
                && d.nextAttemptAt == leaseUntil)
            .ExecuteUpdateAsync(s => s
                .SetProperty(d => d.attemptCount, newAttemptCount)
                .SetProperty(d => d.status, newStatus)
                .SetProperty(d => d.lastHttpStatus, lastHttpStatus)
                .SetProperty(d => d.lastError, lastError)
                .SetProperty(d => d.deliveredAt, deliveredAt)
                .SetProperty(d => d.nextAttemptAt, nextAttemptAt), ct);
    }

    private static DateTime QuantizeMs(DateTime utcDateTime)
    {
        var msTicks = (utcDateTime.Ticks / TimeSpan.TicksPerMillisecond) * TimeSpan.TicksPerMillisecond;
        return new DateTime(msTicks, DateTimeKind.Utc);
    }
}

/// <summary>Polls and delivers durable outbound webhook events with exponential backoff.</summary>
public sealed class WebhookDeliveryBackgroundService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly NotificationDispatchQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<WebhookDeliveryBackgroundService> _logger;

    public WebhookDeliveryBackgroundService(
        NotificationDispatchQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<WebhookDeliveryBackgroundService> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var drained = false;
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var cycle = scope.ServiceProvider.GetRequiredService<WebhookDeliveryCycle>();
                var processed = await cycle.ProcessDueDeliveriesAsync(ct: stoppingToken);
                drained = processed >= 25;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Webhook outbox cycle failed.");
            }

            if (!drained)
                await _queue.WaitWebhookSignalAsync(PollInterval, stoppingToken);
        }
    }
}
