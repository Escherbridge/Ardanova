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
