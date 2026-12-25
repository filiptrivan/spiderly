using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using IPNetwork = System.Net.IPNetwork;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Trusts X-Forwarded-For and X-Forwarded-Proto from the private networks and the configured proxies.
    /// </summary>
    public static class ForwardedHeadersStartupExtensions
    {
        public static void SpiderlyAddForwardedHeaders(this IServiceCollection services, Settings settings)
        {
            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = settings.ForwardLimit;

                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();

                // Always trust RFC 1918 private networks + loopback (covers Docker, k8s, local reverse proxies)
                options.KnownIPNetworks.Add(IPNetwork.Parse("10.0.0.0/8"));
                options.KnownIPNetworks.Add(IPNetwork.Parse("172.16.0.0/12"));
                options.KnownIPNetworks.Add(IPNetwork.Parse("192.168.0.0/16"));
                options.KnownIPNetworks.Add(IPNetwork.Parse("127.0.0.0/8"));
                options.KnownIPNetworks.Add(IPNetwork.Parse("::1/128"));

                // Add any additional trusted proxy networks (e.g. Cloudflare, AWS CloudFront, etc.)
                foreach (string network in settings.TrustedProxyNetworks)
                {
                    if (!IPNetwork.TryParse(network, out IPNetwork parsed))
                    {
                        throw new InvalidOperationException(
                            $"Invalid CIDR notation in TrustedProxyNetworks: '{network}'. Expected format: 'ip/prefix' (e.g. '10.0.0.0/8').");
                    }

                    options.KnownIPNetworks.Add(parsed);
                }
            });
        }

        /// <summary>
        /// Adds ForwardedHeaders middleware to process X-Forwarded-For and X-Forwarded-Proto headers from trusted proxies.
        /// Must be called early in the pipeline — before CORS, authentication, rate limiting, and exception handling.
        /// </summary>
        public static void SpiderlyConfigureForwardedHeaders(this IApplicationBuilder app)
        {
            app.UseForwardedHeaders();
        }
    }
}
