using System.Collections.Concurrent;

namespace ArdaNova.API.Tests.Middleware;

/// <summary>Regression tests ensuring production logging suppresses EF Core SQL and HttpClient info noise.</summary>
public sealed class LoggingConfigurationTests
{
    private static readonly string[] SuppressedCategories =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.EntityFrameworkCore.Database.Command",
        "System.Net.Http.HttpClient",
    ];

    private static string LocateApiDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "api-server", "src", "ArdaNova.API");
            if (File.Exists(Path.Combine(candidate, "appsettings.json")))
                return candidate;

            var sibling = Path.Combine(current.FullName, "src", "ArdaNova.API");
            if (File.Exists(Path.Combine(sibling, "appsettings.json")))
                return sibling;

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate api-server/src/ArdaNova.API from test base directory.");
    }

    private static IConfigurationRoot LoadConfigFile(string apiDir, string fileName)
    {
        var path = Path.Combine(apiDir, fileName);
        File.Exists(path).Should().BeTrue($"expected {path} to exist");
        return new ConfigurationBuilder()
            .AddJsonFile(path, optional: false, reloadOnChange: false)
            .Build();
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Production.json")]
    public void ConfigFile_SuppressesEntityFrameworkAndHttpClientInfoLogs(string fileName)
    {
        var config = LoadConfigFile(LocateApiDirectory(), fileName);

        Enum.TryParse<LogLevel>(config["Logging:LogLevel:Default"], ignoreCase: true, out var defaultLevel)
            .Should().BeTrue();
        defaultLevel.Should().Be(LogLevel.Information);

        foreach (var category in SuppressedCategories)
        {
            var raw = config[$"Logging:LogLevel:{category}"];
            Enum.TryParse<LogLevel>(raw, ignoreCase: true, out var level)
                .Should().BeTrue($"expected valid LogLevel for {category} in {fileName}");
            ((int)level).Should().BeGreaterThanOrEqualTo(
                (int)LogLevel.Warning,
                $"{category} in {fileName} must be Warning or higher to prevent Railway log rate-limit drops");
        }
    }

    [Fact]
    public void ProductionConfig_UsesSingleLineConsoleFormatterWithoutScopes()
    {
        var config = LoadConfigFile(LocateApiDirectory(), "appsettings.Production.json");

        config["Logging:Console:FormatterName"].Should().Be("simple");
        bool.TryParse(config["Logging:Console:FormatterOptions:SingleLine"], out var singleLine)
            .Should().BeTrue();
        singleLine.Should().BeTrue();
        bool.TryParse(config["Logging:Console:FormatterOptions:IncludeScopes"], out var includeScopes)
            .Should().BeTrue();
        includeScopes.Should().BeFalse();
    }

    [Fact]
    public void ProductionLoggingConfiguration_DropsEfCoreSqlInfo_WhileKeepingWarningsAndRequestLogs()
    {
        var config = LoadConfigFile(LocateApiDirectory(), "appsettings.Production.json");
        var provider = new CapturingLoggerProvider();

        using var factory = LoggerFactory.Create(builder =>
        {
            builder.AddConfiguration(config.GetSection("Logging"));
            builder.AddProvider(provider);
        });

        var efCommandLogger = factory.CreateLogger("Microsoft.EntityFrameworkCore.Database.Command");
        var httpClientLogger = factory.CreateLogger("System.Net.Http.HttpClient");
        var requestLogger = factory.CreateLogger("ArdaNova.API.Middleware.RequestLoggingMiddleware");

        efCommandLogger.LogInformation("Executed DbCommand SELECT 1");
        httpClientLogger.LogInformation("Sending HTTP request GET https://example.test");
        efCommandLogger.LogWarning("Slow query detected");
        requestLogger.LogInformation("HTTP GET /health responded 200 in 2 ms");

        provider.Entries.Should().ContainSingle(e => e.Category == "Microsoft.EntityFrameworkCore.Database.Command" && e.Level == LogLevel.Warning);
        provider.Entries.Should().NotContain(e => e.Category == "Microsoft.EntityFrameworkCore.Database.Command" && e.Level == LogLevel.Information);
        provider.Entries.Should().NotContain(e => e.Category == "System.Net.Http.HttpClient" && e.Level == LogLevel.Information);
        provider.Entries.Should().ContainSingle(e => e.Category == "ArdaNova.API.Middleware.RequestLoggingMiddleware" && e.Level == LogLevel.Information);
    }

    private sealed record CapturedEntry(string Category, LogLevel Level, string Message);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<CapturedEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose() { }

        private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
                => entries.Enqueue(new CapturedEntry(category, logLevel, formatter(state, exception)));
        }
    }
}
