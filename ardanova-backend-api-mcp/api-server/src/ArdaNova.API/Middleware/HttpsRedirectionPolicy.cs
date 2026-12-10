using Microsoft.Extensions.Configuration;

namespace ArdaNova.API.Middleware;

/// <summary>
/// Enables ASP.NET Core HTTPS redirection only when the host explicitly listens on or
/// configures an HTTPS port. Prevents spurious HttpsRedirectionMiddleware warnings
/// when running HTTP-only behind a TLS-terminating edge proxy (e.g. Railway).
/// </summary>
public static class HttpsRedirectionPolicy
{
    private static readonly string[] PortKeys =
    [
        "HttpsRedirection:HttpsPort",
        "HTTPS_PORT",
        "ASPNETCORE_HTTPS_PORTS",
        "HTTPS_PORTS",
    ];

    private static readonly string[] UrlKeys =
    [
        "URLS",
        "ASPNETCORE_URLS",
    ];

    public static bool ShouldEnable(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        foreach (var key in PortKeys)
        {
            if (HasPositivePort(configuration[key]))
                return true;
        }

        foreach (var key in UrlKeys)
        {
            if (HasHttpsEndpoint(configuration[key]))
                return true;
        }

        return false;
    }

    private static bool HasPositivePort(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var port) && port is > 0 and <= 65535)
                return true;
        }

        return false;
    }

    private static bool HasHttpsEndpoint(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
