namespace ArdaNova.Infrastructure.Notifications;

using ArdaNova.Application.Services.Interfaces;

/// <summary>
/// Thread-safe dispatcher that enqueues committed notifications into the background channel
/// so Email, Web Push, and outbound webhook outbox staging execute strictly post-commit.
/// </summary>
public sealed class NotificationExternalDispatcher : INotificationExternalDispatcher
{
    private readonly NotificationDispatchQueue _queue;

    public NotificationExternalDispatcher(NotificationDispatchQueue queue)
    {
        _queue = queue;
    }

    public void EnqueueCommitted(NotificationDispatchWorkItem item)
    {
        _queue.EnqueueNotification(item);
    }
}
