using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArdaNova.API.Middleware;

/// <summary>Per-actor fixed-window request budget; service-key-only calls share the BFF and are not limited. See AGENTS.md §Rate limiting.</summary>
public static class ActorRateLimiting
{
    public const string PermitsPerMinuteKey = "RateLimiting:ActorRequestsPerMinute";
    public const int DefaultPermitsPerMinute = 600;
    public const string TooManyRequestsMessage = "Too many requests. Try again shortly.";
    public const string AccountHandoffPolicy = "account-handoff";
    public const int AccountHandoffPermitsPerMinute = 6;
    public const string AccountLinkConfirmPolicy = "account-link-confirm";
    public const int AccountLinkConfirmPermitsPerMinute = 6;
    public const string AccountHandoffBeginPolicy = "account-handoff-begin";
    public const int AccountHandoffBeginPermitsPerHour = 3;
    public const string MediaReadPolicy = "media-read";
    public const int MediaReadPermitsPerMinute = 600;
    /// <summary>List-row social reads: per actor, else per forwarded address (the media-read partitioning).</summary>
    public const string FeedSocialReadPolicy = "feed-social-read";
    public const int MediaUnknownReaderPermitsPerMinute = 120;
    /// <summary>Total across every media reader, i.e. per service-key caller (the only caller there is).</summary>
    public const int MediaReadGlobalPermitsPerMinute = 60_000;
    /// <summary>End-user IP set by the client proxy; honoured only because every caller here already holds the service key.</summary>
    public const string ClientIpHeader = "X-Forwarded-Client-Ip";

    public static IServiceCollection AddArdaNovaActorRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var configured = configuration.GetValue<int?>(PermitsPerMinuteKey);
        var permits = configured is > 0 ? configured.Value : DefaultPermitsPerMinute;

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    ActorAssertionMiddleware.TryGetActorId(context.User, out var actorId)
                        ? RateLimitPartition.GetFixedWindowLimiter(actorId, _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = permits,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0,
                        })
                        : RateLimitPartition.GetNoLimiter(string.Empty)),
                // Safety cap across all media readers, far above any one client's budget.
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    context.Request.Path.StartsWithSegments("/api/media")
                        ? RateLimitPartition.GetFixedWindowLimiter("media-global", _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = MediaReadGlobalPermitsPerMinute,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0,
                        })
                        : RateLimitPartition.GetNoLimiter(string.Empty)));
            // Begin/resend budget per verified actor; unauthenticated callers get no shared bucket (the 401 comes first).
            options.AddPolicy(AccountHandoffPolicy, context =>
                ActorAssertionMiddleware.TryGetActorId(context.User, out var actorId)
                    ? RateLimitPartition.GetFixedWindowLimiter(actorId, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = AccountHandoffPermitsPerMinute,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    })
                    : RateLimitPartition.GetNoLimiter(string.Empty));
            // Its own bucket so resends and reads cannot starve the member's confirm (and the reverse).
            options.AddPolicy(AccountLinkConfirmPolicy, context =>
                ActorAssertionMiddleware.TryGetActorId(context.User, out var actorId)
                    ? RateLimitPartition.GetFixedWindowLimiter(actorId, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = AccountLinkConfirmPermitsPerMinute,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    })
                    : RateLimitPartition.GetNoLimiter(string.Empty));
            // A begin can mint a new 72 h handoff AZOA never supersedes, so it gets a much tighter hourly budget.
            options.AddPolicy(AccountHandoffBeginPolicy, context =>
                ActorAssertionMiddleware.TryGetActorId(context.User, out var actorId)
                    ? RateLimitPartition.GetFixedWindowLimiter(actorId, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = AccountHandoffBeginPermitsPerHour,
                        Window = TimeSpan.FromHours(1),
                        QueueLimit = 0,
                    })
                    : RateLimitPartition.GetNoLimiter(string.Empty));
            options.AddPolicy(MediaReadPolicy, MediaReadPartition);
            options.AddPolicy(FeedSocialReadPolicy, MediaReadPartition);
            options.OnRejected = (rejection, _) =>
            {
                if (rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    rejection.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                return new ValueTask(ApiErrorEnvelope.WriteAsync(
                    rejection.HttpContext,
                    StatusCodes.Status429TooManyRequests,
                    TooManyRequestsMessage));
            };
        });
        return services;
    }

    /// <summary>One budget per reader: the actor when asserted, else the end-user IP the proxy forwarded, else a shared anonymous bucket.</summary>
    public static RateLimitPartition<string> MediaReadPartition(HttpContext context)
    {
        // Only a service-key-authenticated caller (the client proxy) may name the end-user IP, and it must parse.
        var forwarded = context.User.Identity?.IsAuthenticated == true
            ? context.Request.Headers[ClientIpHeader].ToString()
            : string.Empty;
        var reader = ActorAssertionMiddleware.TryGetActorId(context.User, out var actorId)
            ? "actor:" + actorId
            : System.Net.IPAddress.TryParse(forwarded, out var ip)
                ? "ip:" + ip
                : "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(reader, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = reader == "unknown" ? MediaUnknownReaderPermitsPerMinute : MediaReadPermitsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    }

    /// <summary>Must run after <c>UseActorAssertions</c>, which is what names the partition.</summary>
    public static IApplicationBuilder UseArdaNovaActorRateLimiting(this IApplicationBuilder app)
        => app.UseRateLimiter();
}
