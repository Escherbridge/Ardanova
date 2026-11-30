using System.IO.Pipelines;
using System.Text.Json;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.MCP.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ArdaNova.MCP.Tools;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Moq;

namespace ArdaNova.MCP.Tests;

// The stdio host has no trusted end-user principal (Tools/AGENTS.md), so no MCP tool may mutate on a caller-supplied identity.
public sealed class McpToolAuthorityTests : IAsyncLifetime
{
    private readonly Mock<IActivityService> _activities = new();
    private readonly Mock<INotificationService> _notifications = new();
    private readonly Mock<IUserStreakService> _streaks = new();
    private readonly Mock<IReferralService> _referrals = new();
    private readonly Mock<IUserService> _users = new();
    private readonly Mock<IGuildService> _guilds = new();
    private IHost _host = null!;
    private IMcpClient _client = null!;

    public async Task InitializeAsync()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(_activities.Object);
        builder.Services.AddSingleton(_notifications.Object);
        builder.Services.AddSingleton(_streaks.Object);
        builder.Services.AddSingleton(_referrals.Object);
        builder.Services.AddSingleton(_guilds.Object);
        builder.Services.AddSingleton(Mock.Of<IMembershipCredentialService>());
        builder.Services.AddSingleton(_users.Object);
        builder.Services.AddSingleton(Mock.Of<IProjectVisibility>());
        // The same extension Program.cs calls, over in-memory pipes instead of stdio.
        builder.Services.AddArdaNovaMcpServer(mcp =>
            mcp.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream()));
        _host = builder.Build();
        await _host.StartAsync();

        _client = await McpClientFactory.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()));
    }

    public async Task DisposeAsync()
    {
        await _client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
    }

    // Exact allow-list: adding or removing any tool must be a reviewed edit to this set.
    private static readonly string[] AllowedTools =
    [
        "activity_get_by_id", "activity_get_by_project_id", "activity_get_by_user_id",
        "guild_get_by_id", "guild_get_by_owner", "guild_get_by_slug", "guild_get_paged", "guild_get_verified",
        "membership_credential_check", "membership_credential_get_active_by_project", "membership_credential_get_by_id",
        "membership_credential_get_by_project", "membership_credential_get_by_user",
        "notification_get_summary",
        "project_get_all", "project_get_by_category", "project_get_by_id", "project_get_by_slug",
        "project_get_by_user", "project_get_featured", "project_get_paged",
        "referral_get_by_code", "referral_get_by_id", "referral_get_by_referrer",
        "streak_get_by_user_id",
        "user_get_by_id", "user_get_paged",
    ];

    [Fact]
    public async Task The_registered_tool_set_equals_the_allow_list_and_every_tool_is_read_only()
    {
        var tools = await _client.ListToolsAsync();

        tools.Select(tool => tool.Name).Should().BeEquivalentTo(AllowedTools);
        tools.Where(tool => tool.ProtocolTool.Annotations?.ReadOnlyHint != true).Select(tool => tool.Name)
            .Should().BeEmpty("every tool must be declared ReadOnly");
    }

    private static UserDto SampleUser(string id) => new()
    {
        Id = id, Email = $"{id}@private.example", Phone = "+15550100", Name = $"Name {id}", Bio = "bio",
        Role = ArdaNova.Domain.Models.Enums.UserRole.ADMIN, EmailVerified = DateTime.UtcNow, TrustScore = 9.5m,
    };

    [Fact]
    public async Task User_paged_is_capped_at_50_and_exposes_no_contact_or_role_data()
    {
        _users.Setup(service => service.GetPagedAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int page, int size, CancellationToken _) => Result<PagedResult<UserDto>>.Success(
                new PagedResult<UserDto>(Enumerable.Range(0, Math.Min(size, 10_000)).Select(i => SampleUser($"u{i}")).ToList(), 10_000, page, size)));

        var result = await _client.CallToolAsync("user_get_paged", new Dictionary<string, object?> { ["page"] = 1, ["pageSize"] = 10_000 });

        var text = result.Content[0].Text!;
        using var document = JsonDocument.Parse(text);
        document.RootElement.GetProperty("items").GetArrayLength().Should().BeLessOrEqualTo(50);
        AssertNoPrivateFields(text);
    }

    [Fact]
    public async Task User_by_id_returns_the_public_profile_only()
    {
        _users.Setup(service => service.GetByIdAsync("u1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<UserDto>.Success(SampleUser("u1")));

        var result = await _client.CallToolAsync("user_get_by_id", new Dictionary<string, object?> { ["id"] = "u1" });

        result.Content[0].Text.Should().Contain("Name u1");
        AssertNoPrivateFields(result.Content[0].Text!);
    }

    private static GuildDto SampleGuild(string id) => new()
    {
        Id = id, Name = $"Guild {id}", Slug = $"guild-{id}", Description = "d", OwnerId = "owner",
        Email = $"{id}@guild-private.example", Phone = "+15550199", Address = "1 Secret Street",
    };

    [Fact]
    public async Task Guild_tools_expose_no_contact_fields_and_the_paged_list_is_capped_at_50()
    {
        _guilds.Setup(service => service.GetPagedAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int page, int size, CancellationToken _) => Result<PagedResult<GuildDto>>.Success(
                new PagedResult<GuildDto>(Enumerable.Range(0, Math.Min(size, 10_000)).Select(i => SampleGuild($"g{i}")).ToList(), 10_000, page, size)));
        _guilds.Setup(service => service.GetBySlugAsync("guild-g1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<GuildDto>.Success(SampleGuild("g1")));

        var paged = await _client.CallToolAsync("guild_get_paged", new Dictionary<string, object?> { ["page"] = 1, ["pageSize"] = 10_000 });
        var bySlug = await _client.CallToolAsync("guild_get_by_slug", new Dictionary<string, object?> { ["slug"] = "guild-g1" });

        using var document = JsonDocument.Parse(paged.Content[0].Text!);
        document.RootElement.GetProperty("items").GetArrayLength().Should().BeLessOrEqualTo(50);
        bySlug.Content[0].Text.Should().Contain("Guild g1");
        foreach (var text in new[] { paged.Content[0].Text!, bySlug.Content[0].Text! })
        {
            foreach (var forbidden in new[] { "email", "phone", "address", "guild-private.example", "+15550199", "Secret Street" })
            {
                text.Should().NotContainEquivalentOf(forbidden);
            }
        }
    }

    private static void AssertNoPrivateFields(string json)
    {
        foreach (var forbidden in new[] { "email", "phone", "role", "trustScore", "private.example", "+15550100" })
        {
            json.Should().NotContainEquivalentOf(forbidden);
        }
    }

    [Fact]
    public async Task Read_tools_still_work_through_the_host()
    {
        _notifications
            .Setup(service => service.GetSummaryAsync("user-a", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<NotificationSummaryDto>.Success(new NotificationSummaryDto { TotalCount = 3, UnreadCount = 1 }));

        var result = await _client.CallToolAsync("notification_get_summary", new Dictionary<string, object?> { ["userId"] = "user-a" });

        result.IsError.Should().NotBe(true);
        result.Content[0].Text.Should().Contain("\"unreadCount\":1");
        _notifications.Verify(service => service.GetSummaryAsync("user-a", It.IsAny<CancellationToken>()), Times.Once);
    }
}
