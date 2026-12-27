using Microsoft.Extensions.DependencyInjection;
using Spiderly.Shared.Emailing;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Notifications;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// What <c>AddSpiderly</c> wires for the login code mail on the outbox: its route to Email, the notifier that
    /// authentication brings, the boot check for the outbox, and the Brevo client's own timeout.
    /// </summary>
    [Trait("Size", "medium")]
    public class LoginVerificationEmailRegistrationTests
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

            Assert.Equal(new[] { EmailChannel.ChannelCode }, routes.Routes[typeof(LoginVerificationEmailNotification)]);
        }

        [Fact]
        public void Authentication_without_emailing_routes_no_login_code()
        {
            NotificationRoutingMap routes = Routes(_ => { });

            Assert.False(routes.Routes.ContainsKey(typeof(LoginVerificationEmailNotification)));
        }

        [Fact]
        public void Authentication_with_emailing_and_no_outbox_fails_at_boot()
        {
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                SpiderlyTestApp.AddSpiderly(new ServiceCollection(), spiderly => spiderly
                    .AddAuthentication()
                    .AddEmailing<EmailingService>()));

            Assert.Contains("AddOutbox", error.Message);
        }

        [Fact]
        public void Authentication_brings_the_notifier_that_SecurityServiceBase_takes()
        {
            ServiceCollection services = new();
            SpiderlyTestApp.AddSpiderly(services, spiderly => spiderly.AddAuthentication());

            Assert.Contains(services, d => d.ServiceType == typeof(INotifier));
        }

        private static NotificationRoutingMap Routes(Action<SpiderlyBuilder> configure)
        {
            ServiceCollection services = new();
            SpiderlyTestApp.AddSpiderly(services, spiderly =>
            {
                spiderly.AddAuthentication();
                spiderly.AddOutbox<TestOutboxMessage>();
                configure(spiderly);
            });
            using ServiceProvider provider = services.BuildServiceProvider();
            return provider.GetRequiredService<NotificationRoutingMap>();
        }
    }
}
