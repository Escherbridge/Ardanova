namespace ArdaNova.MCP.Tools;

using System.ComponentModel;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ModelContextProtocol.Server;

[McpServerToolType]
public class UserTools
{
    // Server-side page cap: the caller chooses pageSize, so one call must not dump the table.
    public const int MaxPageSize = 50;

    private readonly IUserService _userService;

    public UserTools(IUserService userService)
    {
        _userService = userService;
    }

    [McpServerTool(Name = "user_get_by_id", ReadOnly = true)]
    [Description("Retrieves a user by their unique identifier")]
    public async Task<UserPublicProfileDto?> GetUserById(
        [Description("The unique identifier of the user")] string id,
        CancellationToken ct = default)
    {
        var result = await _userService.GetByIdAsync(id, ct);
        return result.IsSuccess ? UserPublicProfileDto.From(result.Value!) : null;
    }

    [McpServerTool(Name = "user_get_paged", ReadOnly = true)]
    [Description("Retrieves users with pagination")]
    public async Task<PagedResult<UserPublicProfileDto>?> GetPagedUsers(
        [Description("Page number (1-based)")] int page = 1,
        [Description("Number of items per page")] int pageSize = 10,
        CancellationToken ct = default)
    {
        var result = await _userService.GetPagedAsync(Math.Max(1, page), Math.Clamp(pageSize, 1, MaxPageSize), ct);
        return result.IsSuccess ? result.Value!.Map(UserPublicProfileDto.From) : null;
    }
}
