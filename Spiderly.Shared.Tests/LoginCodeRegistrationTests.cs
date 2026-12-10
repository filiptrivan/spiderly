using Microsoft.Extensions.DependencyInjection;
using Spiderly.Shared.Emailing;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Notifications;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// What <c>AddSpiderly</c> wires for the login code mail on the outbox: its route to Email, the boot check that
    /// authentication has the outbox and the notifier, and the Brevo client's own timeout.
    /// </summary>
    public class LoginCodeRegistrationTests
    {
        [Fact]
        public void The_Brevo_client_times_out_after_10_seconds()
        {
            ServiceCollection services = new();
            services.SpiderlyAddBrevoHttpClient(new EmailOptions { BrevoApiKey = "test-key" });
            using ServiceProvider provider = services.BuildServiceProvider();

            HttpClient client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("Brevo");

            Assert.Equal(TimeSpan.FromSeconds(10), client.Timeout);
        }

        [Fact]
        public void Authentication_with_emailing_routes_the_login_code_to_Email()
        {
            NotificationRoutingMap routes = Routes(spiderly => spiderly.AddEmailing<EmailingService>());

            Assert.Equal(new[] { EmailChannel.ChannelCode }, routes.Routes[typeof(LoginCodeNotification)]);
        }

        [Fact]
        public void Authentication_without_emailing_routes_no_login_code()
        {
            NotificationRoutingMap routes = Routes(_ => { });

            Assert.False(routes.Routes.ContainsKey(typeof(LoginCodeNotification)));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void Authentication_without_the_outbox_or_the_notifier_fails_at_boot(bool outbox, bool notifications)
        {
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                SpiderlyTestApp.AddSpiderly(new ServiceCollection(), spiderly =>
                {
                    spiderly.AddAuthentication();
                    if (outbox)
                        spiderly.AddOutbox<TestOutboxMessage>();
                    if (notifications)
                        spiderly.AddNotifications(_ => { });
                }));

            Assert.Contains("login code", error.Message);
        }

        private static NotificationRoutingMap Routes(Action<SpiderlyBuilder> configure)
        {
            ServiceCollection services = new();
            SpiderlyTestApp.AddSpiderly(services, spiderly =>
            {
                spiderly.AddAuthentication();
                spiderly.AddOutbox<TestOutboxMessage>();
                spiderly.AddNotifications(_ => { });
                configure(spiderly);
            });
            using ServiceProvider provider = services.BuildServiceProvider();
            return provider.GetRequiredService<NotificationRoutingMap>();
        }
    }
}
