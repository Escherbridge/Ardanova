using ArdaNova.API.Middleware;

namespace ArdaNova.API.Tests.Middleware;

public sealed class HttpsRedirectionPolicyTests
{
    private static IConfiguration BuildConfig(params (string Key, string? Value)[] entries)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(entries.Select(e => new KeyValuePair<string, string?>(e.Key, e.Value)))
            .Build();

    [Fact]
    public void HttpOnlyContainer_BehindTlsTerminatingProxy_DisablesHttpsRedirection()
    {
        var config = BuildConfig(
            ("ASPNETCORE_URLS", "http://+:8080"),
            ("HTTPS_PORTS", ""),
            ("HTTP_PORTS", "8080"));

        HttpsRedirectionPolicy.ShouldEnable(config).Should().BeFalse();
    }

    [Fact]
    public void EmptyConfiguration_DisablesHttpsRedirection()
    {
        HttpsRedirectionPolicy.ShouldEnable(BuildConfig()).Should().BeFalse();
    }

    [Theory]
    [InlineData("HTTPS_PORT", "443")]
    [InlineData("ASPNETCORE_HTTPS_PORTS", "8443")]
    [InlineData("HTTPS_PORTS", ";8443;")]
    [InlineData("HttpsRedirection:HttpsPort", "5001")]
    [InlineData("ASPNETCORE_URLS", "http://+:8080;https://+:8443")]
    [InlineData("URLS", "HTTPS://localhost:5001")]
    public void ExplicitHttpsPortOrUrl_EnablesHttpsRedirection(string key, string value)
    {
        var config = BuildConfig((key, value));

        HttpsRedirectionPolicy.ShouldEnable(config).Should().BeTrue();
    }

    [Theory]
    [InlineData("HTTPS_PORT", "0")]
    [InlineData("HTTPS_PORT", "-1")]
    [InlineData("HTTPS_PORT", "65536")]
    [InlineData("HTTPS_PORT", "not-a-port")]
    [InlineData("ASPNETCORE_URLS", "http://+:8080")]
    [InlineData("URLS", "http://0.0.0.0:8080;")]
    public void InvalidPortsAndHttpOnlyUrls_KeepHttpsRedirectionDisabled(string key, string value)
    {
        var config = BuildConfig((key, value));

        HttpsRedirectionPolicy.ShouldEnable(config).Should().BeFalse();
    }
}
