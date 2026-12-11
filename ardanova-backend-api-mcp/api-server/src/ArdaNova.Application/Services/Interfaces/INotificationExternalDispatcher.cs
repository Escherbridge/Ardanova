namespace ArdaNova.Application.Services.Interfaces;

/// <summary>
/// Work item queued after notification persistence commits for Email, Web Push, and isolated webhook outbox staging.
/// </summary>
public sealed record NotificationDispatchWorkItem(
    string NotificationId,
    string? ProjectId = null,
    string? DomainEventType = null,
    bool IncludeWebhooks = true);

/// <summary>
/// Dispatches committed notifications to external user channels (Email, Web Push, and Outbound Webhooks)
/// outside caller request transactions.
/// </summary>
public interface INotificationExternalDispatcher
{
    /// <summary>
    /// Enqueues a committed notification for asynchronous Email, Web Push, and isolated webhook outbox fanout.
    /// Implementations must never throw into callers or perform blocking I/O on the request thread.
    /// </summary>
    void EnqueueCommitted(NotificationDispatchWorkItem item);
}
