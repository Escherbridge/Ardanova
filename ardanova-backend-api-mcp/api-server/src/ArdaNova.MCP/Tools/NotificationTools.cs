namespace ArdaNova.MCP.Tools;

using System.ComponentModel;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ModelContextProtocol.Server;

[McpServerToolType]
public class NotificationTools
{
    private readonly INotificationService _notificationService;

    public NotificationTools(INotificationService notificationService)
    {
        _notificationService = notificationService;
    }

    [McpServerTool(Name = "notification_get_by_id", ReadOnly = true)]
    [Description("Retrieves a notification by its unique identifier")]
    public async Task<NotificationDto?> GetNotificationById(
        [Description("The unique identifier of the notification")] string id,
        CancellationToken ct = default)
    {
        var result = await _notificationService.GetByIdAsync(id, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "notification_get_summary", ReadOnly = true)]
    [Description("Gets notification summary (total and unread count) for a user")]
    public async Task<NotificationSummaryDto?> GetNotificationSummary(
        [Description("The user ID")] string userId,
        CancellationToken ct = default)
    {
        var result = await _notificationService.GetSummaryAsync(userId, ct);
        return result.IsSuccess ? result.Value : null;
    }
}
