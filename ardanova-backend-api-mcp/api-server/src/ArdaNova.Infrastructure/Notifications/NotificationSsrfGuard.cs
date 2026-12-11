namespace ArdaNova.Infrastructure.Notifications;

using System.Net;
using System.Net.Sockets;

/// <summary>
/// Enforces HTTPS-only, non-private, non-redirecting egress rules for user-supplied
/// Web Push endpoints and outbound webhook URLs, matching the SSRF posture in <c>ssrf-guard.ts</c>.
/// </summary>
public static class NotificationSsrfGuard
{
    public const int MaxDestinationUrlLength = 2048;

    private static readonly HashSet<string> ExactPushHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "fcm.googleapis.com",
        "android.googleapis.com",
        "push.services.mozilla.com",
        "push.apple.com",
        "notify.windows.com",
    };

    private static readonly string[] SuffixPushHosts =
    [
        ".push.services.mozilla.com",
        ".push.apple.com",
        ".notify.windows.com",
    ];

    /// <summary>Returns <c>true</c> if <paramref name="host"/> matches an approved Web Push service domain.</summary>
    public static bool IsAllowedPushHost(string host)
    {
        var normalized = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (ExactPushHosts.Contains(normalized))
            return true;

        foreach (var suffix in SuffixPushHosts)
        {
            if (normalized.Length > suffix.Length && normalized.EndsWith(suffix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>Validates that an IP address is strictly global/public (not loopback, RFC 1918, CGNAT, link-local, metadata, or special-use).</summary>
    public static bool IsPublicIpAddress(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return IsPublicIpv4Bytes(address.GetAddressBytes());

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
            return false;

        if (address.ScopeId != 0
            || address.IsIPv6Multicast
            || address.IsIPv6LinkLocal
            || address.IsIPv6SiteLocal
            || address.IsIPv6UniqueLocal)
            return false;

        if (address.IsIPv4MappedToIPv6)
            return IsPublicIpv4Bytes(address.MapToIPv4().GetAddressBytes());

        var bytes = address.GetAddressBytes();
        if (bytes.Length != 16)
            return false;

        var w0 = (ushort)((bytes[0] << 8) | bytes[1]);
        var w1 = (ushort)((bytes[2] << 8) | bytes[3]);
        var w2 = (ushort)((bytes[4] << 8) | bytes[5]);
        var w3 = (ushort)((bytes[6] << 8) | bytes[7]);
        var w4 = (ushort)((bytes[8] << 8) | bytes[9]);
        var w5 = (ushort)((bytes[10] << 8) | bytes[11]);

        // Well-known NAT64 prefix 64:ff9b::/96 -> inspect embedded IPv4 tail
        if (w0 == 0x0064 && w1 == 0xff9b && w2 == 0 && w3 == 0 && w4 == 0 && w5 == 0)
            return IsPublicIpv4Bytes(bytes[12..16]);

        // Only global unicast 2000::/3 is allowed
        if ((w0 & 0xe000) != 0x2000)
            return false;

        // Exclude IETF protocol assignments 2001::/23 (0x2001 / 0x0000..0x01ff)
        if (w0 == 0x2001 && (w1 & 0xfe00) == 0)
            return false;

        // Exclude documentation prefixes 2001:db8::/32 and 3fff::/20
        if (w0 == 0x2001 && w1 == 0x0db8)
            return false;
        if (w0 == 0x3fff && (w1 & 0xf000) == 0)
            return false;

        // Exclude deprecated 6to4 (2002::/16)
        if (w0 == 0x2002)
            return false;

        return true;
    }

    private static bool IsPublicIpv4Bytes(ReadOnlySpan<byte> octets)
    {
        if (octets.Length != 4)
            return false;

        var a = octets[0];
        var b = octets[1];
        var c = octets[2];

        if (a == 0 || a == 10 || a == 127)
            return false;
        if (a == 100 && b >= 64 && b <= 127) // CGNAT 100.64.0.0/10
            return false;
        if (a == 169 && b == 254) // Link-local / cloud metadata
            return false;
        if (a == 172 && b >= 16 && b <= 31)
            return false;
        if (a == 192 && b == 0 && (c == 0 || c == 2))
            return false;
        if (a == 192 && b == 88 && c == 99) // 6to4 anycast
            return false;
        if (a == 192 && b == 168)
            return false;
        if (a == 198 && (b == 18 || b == 19)) // Benchmarking
            return false;
        if (a == 198 && b == 51 && c == 100) // TEST-NET-2
            return false;
        if (a == 203 && b == 0 && c == 113) // TEST-NET-3
            return false;
        if (a >= 224) // Multicast & reserved
            return false;

        return true;
    }

    /// <summary>
    /// Validates destination URL syntax, HTTPS requirement, optional push-service host allowlist,
    /// and ensures every DNS/literal IP address is strictly public. Returns the validated URI and resolved public IPs.
    /// </summary>
    public static async Task<(Uri Destination, IPAddress[] Addresses)> ValidateDestinationAsync(
        string? rawUrl,
        bool enforcePushAllowlist = false,
        Func<string, CancellationToken, Task<IPAddress[]>>? dnsResolver = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) || rawUrl.Trim().Length > MaxDestinationUrlLength)
            throw new InvalidOperationException("Destination URL is missing or exceeds 2048 characters.");

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
            throw new InvalidOperationException("Destination URL is malformed.");

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Destination URL must use HTTPS.");

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("Destination URL must not embed credentials or fragments.");

        if (enforcePushAllowlist && !uri.IsDefaultPort && uri.Port != 443)
            throw new InvalidOperationException("Push subscription endpoint must use standard HTTPS port 443.");

        var host = uri.IdnHost.Trim('[', ']');
        var addresses = await ValidateHostAndResolveAsync(host, enforcePushAllowlist, dnsResolver, ct);
        return (uri, addresses);
    }

    /// <summary>
    /// Validates destination host semantics, optional push host allowlist, literal IPs, or DNS records
    /// directly without URI re-parsing so both URL validation and socket connection checks stay symmetric.
    /// </summary>
    public static async Task<IPAddress[]> ValidateHostAndResolveAsync(
        string? rawHost,
        bool enforcePushAllowlist = false,
        Func<string, CancellationToken, Task<IPAddress[]>>? dnsResolver = null,
        CancellationToken ct = default)
    {
        var host = rawHost?.Trim().Trim('[', ']').TrimEnd('.');
        if (string.IsNullOrWhiteSpace(host)
            || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Destination host is invalid.");
        }

        if (enforcePushAllowlist && !IsAllowedPushHost(host))
            throw new InvalidOperationException("Push subscription endpoint host is not allowlisted.");

        if (IPAddress.TryParse(host, out var literalIp))
        {
            if (!IsPublicIpAddress(literalIp))
                throw new InvalidOperationException("Destination IP address is not publicly routable.");
            return [literalIp];
        }

        IPAddress[] resolved;
        try
        {
            resolved = dnsResolver is not null
                ? await dnsResolver(host, ct)
                : await Dns.GetHostAddressesAsync(host, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Destination host DNS lookup failed: {ex.Message}", ex);
        }

        if (resolved.Length == 0)
            throw new InvalidOperationException("Destination hostname could not be resolved.");

        if (resolved.Any(ip => !IsPublicIpAddress(ip)))
            throw new InvalidOperationException("Destination resolved to a non-public IP address.");

        return resolved;
    }

    /// <summary>
    /// Creates a hardened <see cref="SocketsHttpHandler"/> that disables redirects, proxies, and cookies,
    /// and validates DNS resolution immediately prior to establishing the TCP socket.
    /// </summary>
    public static SocketsHttpHandler CreateHardenedHandler(
        bool enforcePushAllowlist = false,
        Func<string, CancellationToken, Task<IPAddress[]>>? dnsResolver = null)
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            ConnectCallback = async (context, cancellationToken) =>
            {
                if (enforcePushAllowlist && context.DnsEndPoint.Port != 443)
                    throw new InvalidOperationException("Push subscription endpoint must use standard HTTPS port 443.");

                var addresses = await ValidateHostAndResolveAsync(
                    context.DnsEndPoint.Host,
                    enforcePushAllowlist,
                    dnsResolver,
                    cancellationToken);

                Exception? lastError = null;
                foreach (var address in addresses)
                {
                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                    {
                        NoDelay = true,
                    };
                    try
                    {
                        await socket.ConnectAsync(address, context.DnsEndPoint.Port, cancellationToken);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex)
                    {
                        socket.Dispose();
                        lastError = ex;
                    }
                }

                throw lastError ?? new SocketException((int)SocketError.HostUnreachable);
            },
        };
    }
}
