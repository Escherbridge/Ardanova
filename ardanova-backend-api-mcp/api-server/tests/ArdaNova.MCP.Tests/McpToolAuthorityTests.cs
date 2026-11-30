using System.IO.Pipelines;
using System.Text.Json;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.MCP.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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
        builder.Services.AddSingleton(Mock.Of<IGuildService>());
        builder.Services.AddSingleton(Mock.Of<IMembershipCredentialService>());
        builder.Services.AddSingleton(Mock.Of<IUserService>());
        builder.Services.AddSingleton(Mock.Of<IWalletService>());
        builder.Services.AddSingleton(Mock.Of<IProjectVisibility>());
        // Same registration as ArdaNova.MCP/Program.cs, over in-memory pipes instead of stdio.
        builder.Services
            .AddMcpServer()
            .WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream())
            .WithToolsFromAssembly(typeof(UserTools).Assembly);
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

    private static readonly string[] IdentityParameterNames =
        ["userid", "ownerid", "referrerid", "actorid", "memberid", "creatorid", "authorid", "recipientid", "delegatorid", "delegateid", "accountid"];

    private static bool IsReadOnlyName(string name) => name.Contains("_get_") || name.EndsWith("_check");

    [Fact]
    public async Task No_mutating_tool_in_the_listed_surface_accepts_an_identity_argument()
    {
        var tools = await _client.ListToolsAsync();
        tools.Should().NotBeEmpty();

        var offenders = tools
            .Where(tool => !IsReadOnlyName(tool.Name))
            .SelectMany(tool => PropertyNames(tool.JsonSchema)
                .Where(property => IdentityParameterNames.Contains(property.ToLowerInvariant()))
                .Select(property => $"{tool.Name}({property})"))
            .ToList();

        offenders.Should().BeEmpty("a stdio caller is unauthenticated, so an identity argument on a mutating tool is forgeable authority");
    }

    [Fact]
    public async Task The_surface_is_discovery_only()
    {
        var tools = await _client.ListToolsAsync();

        tools.Select(tool => tool.Name).Where(name => !IsReadOnlyName(name))
            .Should().BeEmpty("every MCP tool must be a read until the transport carries a verified principal");
    }

    [Theory]
    [InlineData("activity_create", """{"userId":"user-b","type":"PROJECT_CREATED","entityType":"Project","entityId":"p1","action":"x"}""")]
    [InlineData("notification_create", """{"userId":"user-b","type":"SYSTEM","title":"t","message":"m"}""")]
    [InlineData("notification_mark_read", """{"id":"n1"}""")]
    [InlineData("notification_mark_all_read", """{"userId":"user-b"}""")]
    [InlineData("streak_record_activity", """{"userId":"user-b"}""")]
    [InlineData("streak_reset", """{"userId":"user-b"}""")]
    [InlineData("referral_complete", """{"id":"r1"}""")]
    public async Task A_removed_mutating_tool_cannot_be_called_as_another_user_and_reaches_no_service(string tool, string argumentsJson)
    {
        var arguments = JsonSerializer.Deserialize<Dictionary<string, object?>>(argumentsJson)!;

        var refused = false;
        try
        {
            var result = await _client.CallToolAsync(tool, arguments);
            refused = result.IsError == true;
        }
        catch (Exception)
        {
            refused = true;
        }

        refused.Should().BeTrue();
        // Loose mocks record any call that reached a service, even one that then fails.
        _activities.VerifyNoOtherCalls();
        _notifications.VerifyNoOtherCalls();
        _streaks.VerifyNoOtherCalls();
        _referrals.VerifyNoOtherCalls();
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

    private static IEnumerable<string> PropertyNames(JsonElement schema) =>
        schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out var properties)
            ? properties.EnumerateObject().Select(property => property.Name)
            : [];
}
