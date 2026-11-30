namespace ArdaNova.MCP.Tools;

using System.ComponentModel;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ModelContextProtocol.Server;

[McpServerToolType]
public class GuildTools
{
    // Server-side page cap: the caller chooses pageSize, so one call must not dump the table.
    public const int MaxPageSize = 50;

    private readonly IGuildService _guildService;

    public GuildTools(IGuildService guildService)
    {
        _guildService = guildService;
    }

    [McpServerTool(Name = "guild_get_by_id", ReadOnly = true)]
    [Description("Retrieves a guild by its unique identifier")]
    public async Task<GuildPublicDto?> GetGuildById(
        [Description("The unique identifier of the guild")] string id,
        CancellationToken ct = default)
    {
        var result = await _guildService.GetByIdAsync(id, ct);
        return result.IsSuccess ? GuildPublicDto.From(result.Value!) : null;
    }

    [McpServerTool(Name = "guild_get_by_slug", ReadOnly = true)]
    [Description("Retrieves a guild by its URL slug")]
    public async Task<GuildPublicDto?> GetGuildBySlug(
        [Description("The URL-friendly slug of the guild")] string slug,
        CancellationToken ct = default)
    {
        var result = await _guildService.GetBySlugAsync(slug, ct);
        return result.IsSuccess ? GuildPublicDto.From(result.Value!) : null;
    }

    [McpServerTool(Name = "guild_get_paged", ReadOnly = true)]
    [Description("Retrieves guilds with pagination")]
    public async Task<PagedResult<GuildPublicDto>?> GetPagedGuilds(
        [Description("Page number (1-based)")] int page = 1,
        [Description("Number of items per page")] int pageSize = 10,
        CancellationToken ct = default)
    {
        var result = await _guildService.GetPagedAsync(Math.Max(1, page), Math.Clamp(pageSize, 1, MaxPageSize), ct);
        return result.IsSuccess ? result.Value!.Map(GuildPublicDto.From) : null;
    }

    [McpServerTool(Name = "guild_get_by_owner", ReadOnly = true)]
    [Description("Retrieves a guild by its owner's user ID")]
    public async Task<GuildPublicDto?> GetGuildByOwner(
        [Description("The unique identifier of the owner user")] string ownerId,
        CancellationToken ct = default)
    {
        var result = await _guildService.GetByOwnerIdAsync(ownerId, ct);
        return result.IsSuccess ? GuildPublicDto.From(result.Value!) : null;
    }

    [McpServerTool(Name = "guild_get_verified", ReadOnly = true)]
    [Description("Retrieves all verified guilds")]
    public async Task<IReadOnlyList<GuildPublicDto>?> GetVerifiedGuilds(CancellationToken ct = default)
    {
        var result = await _guildService.GetVerifiedAsync(ct);
        return result.IsSuccess ? result.Value!.Select(GuildPublicDto.From).ToList() : null;
    }
}
