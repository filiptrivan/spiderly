using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Spiderly.Shared.IntegrationEvents;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Registers integration events, which ride the transactional outbox.
    /// </summary>
    internal static class IntegrationEventStartupExtensions
    {
        internal static void SpiderlyAddIntegrationEvents(this IServiceCollection services, SpiderlyBuilder builder)
        {
            // Delivery-side code->type registry, built from the explicitly-registered event types (no assembly
            // scanning). Eager singleton, so a duplicate [OutboxCode] — or a non-event/uncoded type — fails loud at boot.
            services.AddSingleton(new CodeTypeRegistry<IIntegrationEvent>(builder.IntegrationEventTypes));

            // The one outbox handler that fans a delivered event out to its IIntegrationEventHandlers.
            services.AddScoped<IOutboxHandler, IntegrationEventOutboxHandler>();

            // Explicit publisher for facts with no aggregate write (webhooks / jobs / security events).
            services.AddScoped<IIntegrationEventPublisher, IntegrationEventPublisher>();

            // The harvest interceptor, closed over the consumer's outbox entity and registered as a singleton
            // ISaveChangesInterceptor so SpiderlyAddDbContext wires it into the context. Stamps raised events into
            // outbox rows (reading [OutboxCode] off the type) in the same transaction as the entity write.
            Type interceptorType = typeof(IntegrationEventOutboxInterceptor<>).MakeGenericType(builder.OutboxEntityType!); // AddSpiderly checks OutboxEnabled before this call
            services.AddSingleton(typeof(ISaveChangesInterceptor), interceptorType);
        }
    }
}
