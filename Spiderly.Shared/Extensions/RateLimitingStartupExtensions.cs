using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spiderly.Shared.Constants;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.RateLimiting;
using System.Threading.RateLimiting;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Registers the global and the blob-upload rate limiters, and logs each rejected request.
    /// </summary>
    public static class RateLimitingStartupExtensions
    {
        public static void SpiderlyAddRateLimiters(this IServiceCollection services, Settings settings)
        {
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
                {
                    // Which class this request belongs to (trusted first-party infra → api-key principal →
                    // per caller key) is a pure decision extracted to GlobalRateLimitPartitioner so the
                    // branch is unit-testable. The trusted hook is opt-in (null detector ⇒ unchanged behavior) and
                    // requires UseAuthentication before UseRateLimiter for the api-key branch to see the
                    // validated principal — the init template's middleware order.
                    ITrustedCallerDetector? trustedCallerDetector =
                        httpContext.RequestServices.GetService<ITrustedCallerDetector>();
                    GlobalRateLimitPartition partition =
                        GlobalRateLimitPartitioner.Resolve(httpContext, settings, trustedCallerDetector);

                    return RateLimitPartition.GetSlidingWindowLimiter(
                        partitionKey: partition.Key,
                        factory: _ => new SlidingWindowRateLimiterOptions
                        {
                            PermitLimit = partition.PermitLimit,
                            Window = TimeSpan.FromSeconds(partition.WindowSeconds),
                            SegmentsPerWindow = 6,
                        }
                    );
                });

                // Customer apps tune the limits via BlobUploadRequestsLimitNumber/Window in appsettings.
                options.AddPolicy(SpiderlyRateLimitPolicies.BlobUpload, httpContext =>
                    RateLimitPartition.GetSlidingWindowLimiter(
                        partitionKey: Helper.GetCallerKey(httpContext),
                        factory: _ => new SlidingWindowRateLimiterOptions
                        {
                            PermitLimit = settings.BlobUploadRequestsLimitNumber,
                            Window = TimeSpan.FromSeconds(settings.BlobUploadRequestsLimitWindow),
                            SegmentsPerWindow = 6,
                        }));

                options.OnRejected = (context, cancellationToken) =>
                {
                    HttpContext httpContext = context.HttpContext;
                    string ip = Helper.GetIPAddressOrUnknown(httpContext);
                    string? apiKeyId = Helper.GetAuthenticatedApiKeyId(httpContext);
                    string path = httpContext.Request.Path;
                    string method = httpContext.Request.Method;

                    string? policyName = "Global";
                    EnableRateLimitingAttribute? rateLimitAttr = httpContext.GetEndpoint()
                        ?.Metadata.GetMetadata<EnableRateLimitingAttribute>();
                    if (rateLimitAttr != null)
                    {
                        policyName = rateLimitAttr.PolicyName;
                    }

                    // Warning-level structured log is the whole signal — the app's log pipeline / error
                    // tracker decides whether rejections alert (a rate-limit storm is telemetry, not mail).
                    ILogger logger = httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("Spiderly.RateLimiting");
                    logger.LogWarning(
                        "Rate limit rejected: Policy={Policy}, IP={IP}, ApiKeyId={ApiKeyId}, Method={Method}, Path={Path}",
                        policyName, ip, apiKeyId, method, path);

                    return ValueTask.CompletedTask;
                };
            });
        }
    }
}
