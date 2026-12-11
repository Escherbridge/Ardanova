namespace ArdaNova.Infrastructure.Notifications;

using System.Threading.Channels;
using ArdaNova.Application.Services.Interfaces;

/// <summary>
/// Thread-safe singleton coordination queues for post-commit notification fanout
/// and immediate wakeup of the transactional webhook outbox worker.
/// </summary>
public sealed class NotificationDispatchQueue : IDisposable
{
    private readonly Channel<NotificationDispatchWorkItem> _notificationChannel = Channel.CreateBounded<NotificationDispatchWorkItem>(
        new BoundedChannelOptions(2048)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

    private readonly SemaphoreSlim _webhookWakeSignal = new(0, 1);

    public ChannelReader<NotificationDispatchWorkItem> Notifications => _notificationChannel.Reader;

    public void EnqueueNotification(NotificationDispatchWorkItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.NotificationId))
            _notificationChannel.Writer.TryWrite(item);
    }

    public void SignalWebhooks()
    {
        if (_webhookWakeSignal.CurrentCount == 0)
        {
            try
            {
                _webhookWakeSignal.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signaled by a concurrent writer.
            }
        }
    }

    public Task<bool> WaitWebhookSignalAsync(TimeSpan timeout, CancellationToken ct)
        => _webhookWakeSignal.WaitAsync(timeout, ct);

    public void Dispose() => _webhookWakeSignal.Dispose();
}
