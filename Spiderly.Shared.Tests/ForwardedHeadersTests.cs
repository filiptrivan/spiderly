using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Spiderly.Shared.Extensions;
using Xunit;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins which proxies <see cref="ForwardedHeadersStartupExtensions.SpiderlyAddForwardedHeaders"/> trusts, through the real
    /// forwarded-headers middleware: a request from a trusted proxy takes the client address from
    /// X-Forwarded-For, and one from any other address keeps its own.
    /// </summary>
    [Trait("Size", "medium")]
    public class ForwardedHeadersTests
    {
        private const string ProxyAddressHeader = "X-Test-Proxy-Address";

        private static IHost StartServer(Settings settings) => new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services => services.SpiderlyAddForwardedHeaders(settings))
                .Configure(app =>
                {
                    app.Use(async (ctx, next) =>
                    {
                        ctx.Connection.RemoteIpAddress = IPAddress.Parse(ctx.Request.Headers[ProxyAddressHeader]!);
                        await next();
                    });
                    app.UseForwardedHeaders();
                    app.Run(ctx => ctx.Response.WriteAsync(ctx.Connection.RemoteIpAddress!.ToString()));
                }))
            .Start();

        private static async Task<string> ClientAddressSeen(IHost server, string proxyAddress)
        {
            HttpRequestMessage request = new(HttpMethod.Get, "/");
            request.Headers.Add(ProxyAddressHeader, proxyAddress);
            request.Headers.Add("X-Forwarded-For", "203.0.113.7");
            HttpResponseMessage response = await server.GetTestClient().SendAsync(request);
            return await response.Content.ReadAsStringAsync();
        }

        [Theory]
        [InlineData("10.1.2.3")]
        [InlineData("172.20.0.1")]
        [InlineData("192.168.5.5")]
        [InlineData("127.0.0.1")]
        [InlineData("127.9.9.9")]
        [InlineData("::1")]
        public async Task A_private_or_loopback_proxy_is_trusted(string proxyAddress)
        {
            using IHost server = StartServer(new Settings());

            Assert.Equal("203.0.113.7", await ClientAddressSeen(server, proxyAddress));
        }

        [Theory]
        [InlineData("173.245.48.1")]
        [InlineData("2400:cb00::1")]
        public async Task A_proxy_in_a_configured_network_is_trusted(string proxyAddress)
        {
            using IHost server = StartServer(new Settings { TrustedProxyNetworks = ["173.245.48.0/20", "2400:cb00::/32"] });

            Assert.Equal("203.0.113.7", await ClientAddressSeen(server, proxyAddress));
        }

        [Fact]
        public async Task A_configured_network_written_with_a_host_address_trusts_its_whole_network()
        {
            using IHost server = StartServer(new Settings { TrustedProxyNetworks = ["173.245.48.1/20"] });

            Assert.Equal("203.0.113.7", await ClientAddressSeen(server, "173.245.63.254"));
        }

        [Fact]
        public async Task A_proxy_outside_every_trusted_network_is_not_trusted()
        {
            using IHost server = StartServer(new Settings { TrustedProxyNetworks = ["173.245.48.0/20"] });

            Assert.Equal("198.51.100.9", await ClientAddressSeen(server, "198.51.100.9"));
        }

        [Theory]
        [InlineData("173.245.48.0")]
        [InlineData("not-an-address/20")]
        [InlineData("173.245.48.0/40")]
        public void A_configured_network_that_is_not_a_cidr_stops_the_app(string network)
        {
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            {
                using IHost server = StartServer(new Settings { TrustedProxyNetworks = [network] });
                server.GetTestClient().GetAsync("/").GetAwaiter().GetResult();
            });
            Assert.Contains(network, ex.Message);
        }
    }
}
