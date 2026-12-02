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
    public const int MediaReadPermitsPerMinute = 3000;

    public static IServiceCollection AddArdaNovaActorRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var configured = configuration.GetValue<int?>(PermitsPerMinuteKey);
        var permits = configured is > 0 ? configured.Value : DefaultPermitsPerMinute;

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                ActorAssertionMiddleware.TryGetActorId(context.User, out var actorId)
                    ? RateLimitPartition.GetFixedWindowLimiter(actorId, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permits,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    })
                    : RateLimitPartition.GetNoLimiter(string.Empty));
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
            // Media reads carry no actor (browsers arrive through the client proxy), so the budget is one shared window.
            options.AddPolicy(MediaReadPolicy, _ => RateLimitPartition.GetFixedWindowLimiter(MediaReadPolicy, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = MediaReadPermitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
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

    /// <summary>Must run after <c>UseActorAssertions</c>, which is what names the partition.</summary>
    public static IApplicationBuilder UseArdaNovaActorRateLimiting(this IApplicationBuilder app)
        => app.UseRateLimiter();
}
