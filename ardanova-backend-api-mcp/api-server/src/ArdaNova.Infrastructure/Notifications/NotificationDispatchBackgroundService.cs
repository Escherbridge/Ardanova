namespace ArdaNova.Infrastructure.Notifications;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Executes single-notification Email (Resend), Web Push, and isolated outbound webhook staging
/// strictly post-commit in its own DI scope.
/// </summary>
public sealed class NotificationDispatchCycle
{
    public const string DefaultNotificationEvent = "notification.created";
    public const int MaxWebhookPayloadBytes = 256 * 1024;

    private readonly ArdaNovaDbContext _dbContext;
    private readonly ResendNotificationEmailService _emailService;
    private readonly WebPushDeliveryService _pushService;
    private readonly NotificationDispatchQueue _queue;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationDispatchCycle> _logger;
    private readonly string _appBaseUrl;

    public NotificationDispatchCycle(
        ArdaNovaDbContext dbContext,
        ResendNotificationEmailService emailService,
        WebPushDeliveryService pushService,
        NotificationDispatchQueue queue,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ILogger<NotificationDispatchCycle> logger)
    {
        _dbContext = dbContext;
        _emailService = emailService;
        _pushService = pushService;
        _queue = queue;
        _timeProvider = timeProvider;
        _logger = logger;
        _appBaseUrl = ResolveAppBaseUrl(configuration);
    }

    public async Task ProcessNotificationAsync(NotificationDispatchWorkItem item, CancellationToken ct)
    {
        var notification = await _dbContext.Notifications
            .AsNoTracking()
            .FirstOrDefaultAsync(n => n.id == item.NotificationId, ct);

        if (notification is null)
            return;

        if (item.IncludeWebhooks)
            await StageWebhooksIsolatedAsync(notification, item.ProjectId, item.DomainEventType, ct);

        var utcNow = _timeProvider.GetUtcNow();
        var preference = await _dbContext.NotificationPreferences
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.userId == notification.userId, ct);

        var emailEnabled = preference?.emailEnabled ?? true;
        var pushEnabled = preference?.pushEnabled ?? true;

        if (preference is not null && QuietHoursEvaluator.IsWithinQuietHours(
                preference.quietStart,
                preference.quietEnd,
                preference.timezone,
                utcNow))
        {
            return;
        }

        if (emailEnabled && _emailService.IsConfigured)
        {
            var email = await _dbContext.Users
                .AsNoTracking()
                .Where(u => u.id == notification.userId)
                .Select(u => u.email)
                .FirstOrDefaultAsync(ct);

            if (!string.IsNullOrWhiteSpace(email))
            {
                await _emailService.SendAsync(
                    email,
                    $"ArdaNova: {notification.title}",
                    BuildPlainTextBody(notification, _appBaseUrl),
                    idempotencyKey: ComputeEmailIdempotencyKey(notification),
                    ct);
            }
        }

        if (!pushEnabled || !_pushService.IsConfigured)
            return;

        var subscriptions = await _dbContext.PushSubscriptions
            .Where(s => s.userId == notification.userId && s.revokedAt == null)
            .ToListAsync(ct);

        if (subscriptions.Count == 0)
            return;

        var pushPayload = new WebPushPayload(
            Title: notification.title,
            Body: notification.message,
            Url: SanitizeRelativePath(notification.actionUrl) ?? "/notifications",
            Tag: $"ardanova-notif-{notification.id}");

        var anyDirty = false;
        foreach (var subscription in subscriptions)
        {
            var result = await _pushService.SendAsync(
                subscription.endpoint,
                subscription.p256dh,
                subscription.auth,
                pushPayload,
                ct: ct);

            if (result.Succeeded)
            {
                subscription.lastSeenAt = utcNow.UtcDateTime;
                anyDirty = true;
            }
            else
            {
                subscription.lastFailedAt = utcNow.UtcDateTime;
                if (result.Expired)
                    subscription.revokedAt = utcNow.UtcDateTime;
                anyDirty = true;

                _logger.LogDebug(
                    "Web Push failed for subscription {SubscriptionId} (expired={Expired}, status={Status}): {Error}",
                    subscription.id,
                    result.Expired,
                    result.StatusCode,
                    result.Error);
            }
        }

        if (anyDirty)
            await _dbContext.SaveChangesAsync(ct);
    }

    private async Task StageWebhooksIsolatedAsync(
        Notification notification,
        string? projectId,
        string? domainEventType,
        CancellationToken ct)
    {
        try
        {
            var userId = notification.userId;
            var hasProject = !string.IsNullOrWhiteSpace(projectId);

            var subscriptions = await _dbContext.WebhookSubscriptions
                .AsNoTracking()
                .Where(s => s.active && (
                    (s.scopeType == "USER" && s.scopeId == userId)
                    || (hasProject && s.scopeType == "PROJECT" && s.scopeId == projectId)))
                .ToListAsync(ct);

            if (subscriptions.Count == 0)
                return;

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var stagedAny = false;

            foreach (var subscription in subscriptions)
            {
                var matchedEvent = ResolveMatchedEvent(subscription.eventTypes, domainEventType);
                if (matchedEvent is null)
                    continue;

                var payloadJson = JsonSerializer.Serialize(new
                {
                    @event = matchedEvent,
                    notificationId = notification.id,
                    userId = notification.userId,
                    projectId,
                    notificationType = notification.type.ToString(),
                    title = notification.title,
                    message = notification.message,
                    actionUrl = notification.actionUrl,
                    postId = notification.postId,
                    createdAt = notification.createdAt,
                });

                if (Encoding.UTF8.GetByteCount(payloadJson) > MaxWebhookPayloadBytes)
                    continue;

                try
                {
                    await _dbContext.WebhookDeliveries.AddAsync(new WebhookDelivery
                    {
                        id = Guid.NewGuid().ToString(),
                        subscriptionId = subscription.id,
                        eventId = notification.id,
                        eventType = matchedEvent,
                        payloadJson = payloadJson,
                        attemptCount = 0,
                        status = "PENDING",
                        nextAttemptAt = now,
                        createdAt = now,
                    }, ct);
                    await _dbContext.SaveChangesAsync(ct);
                    stagedAny = true;
                }
                catch (DbUpdateException ex)
                {
                    // One concurrently deleted WebhookSubscription (FK 23503) must not drop sibling deliveries.
                    _dbContext.ChangeTracker.Clear();
                    _logger.LogDebug(
                        ex,
                        "Skipped webhook staging for subscription {SubscriptionId} on notification {NotificationId}.",
                        subscription.id,
                        notification.id);
                }
            }

            if (stagedAny)
                _queue.SignalWebhooks();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Concurrent subscription deletion (FK 23503) or staging error is isolated to webhooks only.
            _dbContext.ChangeTracker.Clear();
            _logger.LogWarning(
                ex,
                "Isolated webhook outbox staging failed for notification {NotificationId}.",
                notification.id);
        }
    }

    private static string? ResolveMatchedEvent(string[] subscribedEvents, string? domainEventType)
    {
        if (!string.IsNullOrWhiteSpace(domainEventType)
            && Array.Exists(subscribedEvents, e => string.Equals(e, domainEventType, StringComparison.Ordinal)))
        {
            return domainEventType;
        }

        if (Array.Exists(subscribedEvents, e => string.Equals(e, DefaultNotificationEvent, StringComparison.Ordinal)))
            return DefaultNotificationEvent;

        return null;
    }

    private static string ResolveAppBaseUrl(IConfiguration configuration)
    {
        var raw = configuration["NEXTJS_URL"];
        if (string.IsNullOrWhiteSpace(raw))
            raw = Environment.GetEnvironmentVariable("NEXTJS_URL");

        if (!string.IsNullOrWhiteSpace(raw)
            && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed)
            && (parsed.Scheme == Uri.UriSchemeHttps || parsed.Scheme == Uri.UriSchemeHttp))
        {
            return parsed.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        }

        return "https://ardanova.com";
    }

    private static string? SanitizeRelativePath(string? actionUrl)
    {
        var trimmed = actionUrl?.Trim();
        if (string.IsNullOrEmpty(trimmed) || !trimmed.StartsWith('/') || trimmed.StartsWith("//", StringComparison.Ordinal))
            return null;
        return trimmed;
    }

    private static string BuildPlainTextBody(Notification notification, string appBaseUrl)
    {
        var safePath = SanitizeRelativePath(notification.actionUrl);
        var linkLine = safePath is null ? string.Empty : $"\n\nOpen in ArdaNova: {appBaseUrl}{safePath}";

        return $"{notification.title}\n\n{notification.message}{linkLine}\n\nManage notification settings at {appBaseUrl}/settings/notifications";
    }

    private static string ComputeEmailIdempotencyKey(Notification notification)
    {
        var content = $"{notification.id}\n{notification.title}\n{notification.message}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        var shortHex = Convert.ToHexStringLower(hash.AsSpan(0, 8));
        return $"notif-{notification.id}-{shortHex}";
    }
}

/// <summary>Consumes queued committed notification items and dispatches Email/Push/Webhooks outside request transactions.</summary>
public sealed class NotificationDispatchBackgroundService : BackgroundService
{
    private readonly NotificationDispatchQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<NotificationDispatchBackgroundService> _logger;

    public NotificationDispatchBackgroundService(
        NotificationDispatchQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<NotificationDispatchBackgroundService> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in _queue.Notifications.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var cycle = scope.ServiceProvider.GetRequiredService<NotificationDispatchCycle>();
                await cycle.ProcessNotificationAsync(item, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "External notification dispatch failed for {NotificationId}.", item.NotificationId);
            }
        }
    }
}
