namespace ArdaNova.MCP.Tools;

using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

/// <summary>The single place MCP tools are registered; Program.cs and the tests both call it.</summary>
public static class McpServerRegistration
{
    public static IServiceCollection AddArdaNovaMcpServer(
        this IServiceCollection services,
        Action<IMcpServerBuilder> configureTransport)
    {
        var mcp = services.AddMcpServer();
        configureTransport(mcp);
        mcp.WithToolsFromAssembly(typeof(UserTools).Assembly);
        return services;
    }
}
