namespace ArdaNova.MCP.Tools;

using System.ComponentModel;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ModelContextProtocol.Server;

[McpServerToolType]
public class ActivityTools
{
    private readonly IActivityService _activityService;

    public ActivityTools(IActivityService activityService)
    {
        _activityService = activityService;
    }

    [McpServerTool(Name = "activity_get_by_id", ReadOnly = true)]
    [Description("Retrieves an activity by its unique identifier")]
    public async Task<ActivityDto?> GetActivityById(
        [Description("The activity ID")] string id,
        CancellationToken ct = default)
    {
        var result = await _activityService.GetByIdAsync(id, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "activity_get_by_user_id", ReadOnly = true)]
    [Description("Retrieves all activities for a user")]
    public async Task<IReadOnlyList<ActivityDto>?> GetActivitiesByUserId(
        [Description("The user ID")] string userId,
        CancellationToken ct = default)
    {
        var result = await _activityService.GetByUserIdAsync(userId, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "activity_get_by_project_id", ReadOnly = true)]
    [Description("Retrieves all activities for a project")]
    public async Task<IReadOnlyList<ActivityDto>?> GetActivitiesByProjectId(
        [Description("The project ID")] string projectId,
        CancellationToken ct = default)
    {
        var result = await _activityService.GetByProjectIdAsync(projectId, ct);
        return result.IsSuccess ? result.Value : null;
    }
}
