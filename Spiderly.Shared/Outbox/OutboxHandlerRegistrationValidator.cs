using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Outbox
{
    /// <summary>
    /// Fails the boot when two registered <see cref="IOutboxHandler"/>s share a <see cref="IOutboxHandler.Code"/>.
    /// Checked once here, because at send time a duplicate is only one message's failed try: each message of that code
    /// would burn its retries and dead-letter, with no sign that the registration is wrong. Registered by
    /// <c>spiderly.AddOutbox&lt;TOutbox&gt;()</c> as a hosted service, so it sees handlers registered after that call.
    /// </summary>
    public class OutboxHandlerRegistrationValidator : IHostedService
    {
        private readonly IServiceScopeFactory _scopeFactory;

        /// <summary>Creates the validator over the scope factory (handlers are scoped).</summary>
        public OutboxHandlerRegistrationValidator(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        /// <summary>Throws, and so stops the boot, on a duplicate handler code.</summary>
        public Task StartAsync(CancellationToken cancellationToken)
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            OutboxHandlers.ByCode(scope.ServiceProvider.GetServices<IOutboxHandler>());
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>The registered handlers by <see cref="IOutboxHandler.Code"/>.</summary>
    internal static class OutboxHandlers
    {
        // A duplicate Code is a registration bug: fail loud with the offending code rather than letting ToDictionary
        // throw an opaque "same key" ArgumentException.
        internal static Dictionary<string, IOutboxHandler> ByCode(IEnumerable<IOutboxHandler> handlers)
        {
            Dictionary<string, IOutboxHandler> map = new();
            foreach (IOutboxHandler handler in handlers)
            {
                if (!map.TryAdd(handler.Code, handler))
                    throw new InvalidOperationException(
                        $"Duplicate IOutboxHandler.Code '{handler.Code}' registered " +
                        $"({map[handler.Code].GetType().Name} and {handler.GetType().Name}). Codes must be unique.");
            }
            return map;
        }
    }
}
