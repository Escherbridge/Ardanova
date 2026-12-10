namespace ArdaNova.API.Tests;

/// <summary>
/// Creates loopback HttpClients that bypass ambient HTTP_PROXY/HTTPS_PROXY environment
/// variables so in-process WebApplication pipeline tests never route 127.0.0.1 through a proxy.
/// </summary>
internal static class LoopbackHttp
{
    public static HttpClient CreateClient(string baseUrl)
        => new(new SocketsHttpHandler { UseProxy = false })
        {
            BaseAddress = new Uri(baseUrl),
        };
}
