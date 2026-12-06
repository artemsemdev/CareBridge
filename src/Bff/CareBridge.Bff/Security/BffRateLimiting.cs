using System.Globalization;
using System.Threading.RateLimiting;
using CareBridge.Bff.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.Security;

/// <summary>
/// The per-user rate limit of the <c>/api</c>, <c>/fhir</c> and <c>/bff</c> endpoints (#49, #114): a fixed window per subject
/// (<c>sub</c>), or per client IP address for anonymous callers. A rejected request gets <c>429</c> with
/// ProblemDetails and <c>Retry-After</c>. Static files and the dev server are not limited.
/// </summary>
internal static class BffRateLimiting
{
    public static IServiceCollection AddBffRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptions<BffOptions>>((limiter, bff) =>
            {
                var settings = bff.Value.RateLimiting;
                limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                {
                    if (!BffPaths.IsApiOrBff(context.Request))
                    {
                        return RateLimitPartition.GetNoLimiter(string.Empty);
                    }

                    var subject = context.User.FindFirst(BffClaimTypes.Subject)?.Value;
                    var partition = subject is not null
                        ? $"sub:{subject}"
                        : $"ip:{context.Connection.RemoteIpAddress}";
                    return RateLimitPartition.GetFixedWindowLimiter(partition, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = settings.PermitLimit,
                        Window = settings.Window,
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    });
                });
                limiter.OnRejected = async (rejected, _) =>
                {
                    if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    {
                        rejected.HttpContext.Response.Headers.RetryAfter =
                            ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                    }

                    await BffProblems.WriteAsync(
                        rejected.HttpContext,
                        StatusCodes.Status429TooManyRequests,
                        "Too many requests",
                        "The rate limit for this user was reached. Try again later.").ConfigureAwait(false);
                };
            });

        return services;
    }
}
