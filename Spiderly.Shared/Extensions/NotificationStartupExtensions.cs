using Microsoft.Extensions.DependencyInjection;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Notifications;
using Spiderly.Shared.Outbox;
using Spiderly.Shared.Security;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Registers notifications: the routing map, the code-to-type registry, the notifier and its outbox delivery.
    /// </summary>
    internal static class NotificationStartupExtensions
    {
        internal static void SpiderlyAddNotifications(this IServiceCollection services, SpiderlyBuilder builder)
        {
            // Immutable config + the code→type registry are singletons (the registry is built eagerly here so
            // a duplicate [OutboxCode] fails at boot). Everything else is scoped — channels may depend on
            // scoped/transient services (e.g. EmailChannel → IEmailingService), so nothing here is a singleton
            // holding a channel.
            NotificationRoutingBuilder routing = builder.NotificationRouting!; // Set by AddNotifications(...), which sets NotificationsEnabled

            // The login code mail is Spiderly's own notification, so Spiderly routes it. Only with emailing: the
            // Email channel exists only then, and NotificationRoutingValidator fails a route to a missing channel.
            if (builder.AuthenticationEnabled && builder.EmailingEnabled)
                routing.EnsureRoute<LoginVerificationEmailNotification>(EmailChannel.ChannelCode);

            NotificationRoutingMap routingMap = routing.Build();
            services.AddSingleton(routingMap);

            // The route keys ARE the complete deliverable set (an unrouted notification is dropped before serialize),
            // so the shared delivery-side registry is built directly from them — no assembly scanning. Eager, so a
            // duplicate [OutboxCode] fails loud at boot.
            services.AddSingleton(new CodeTypeRegistry<INotification>(routingMap.Routes.Keys));
            services.AddScoped<INotificationRouter, DefaultNotificationRouter>();
            services.AddScoped<NotificationDeliveryExecutor>();
            services.AddScoped<NotificationDeliveryJob>();
            services.AddScoped<INotifier, Notifier>();
            services.AddScoped<IOutboxHandler, NotificationOutboxHandler>();

            // Email is the one built-in channel; it needs the emailing service.
            if (builder.EmailingEnabled)
                services.AddScoped<INotificationChannel, EmailChannel>();

            // Fail fast at startup if a route points at a channel code with no registered channel (otherwise the
            // notification is dropped silently). Runs after the container is built, so it sees channels registered
            // after AddNotifications.
            services.AddHostedService<NotificationRoutingValidator>();
        }
    }
}
