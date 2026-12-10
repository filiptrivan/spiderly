using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Outbox
{
    /// <summary>
    /// Sends each outbox message right after its commit, in the background, never inside the request.
    /// <see cref="OutboxCommitInterceptor{TOutbox}"/> hands it the ids of the messages each commit wrote; this service
    /// sends each one through <see cref="OutboxMessageSender{TOutbox}.TrySendAsync"/> in its own DI scope, as
    /// <see cref="SpiderlyPrincipal.System"/>, the principal the sweep runs as.
    ///
    /// <para>The queue lives in this process only. A restart loses it, and a full queue drops the newest id; the minute
    /// sweep (<see cref="OutboxDispatcherJob{TOutbox}"/>) sends each such message, up to a minute late.</para>
    ///
    /// <para>Registered by <c>spiderly.AddOutbox&lt;TOutbox&gt;()</c> as a singleton and a hosted service.</para>
    /// </summary>
    /// <typeparam name="TOutbox">The consumer's <c>[SpiderlyEntity]</c> implementing <see cref="IOutboxMessage"/>.</typeparam>
    public class OutboxInstantSender<TOutbox> : BackgroundService
        where TOutbox : class, IOutboxMessage, new()
    {
        // At most this many handlers run at the same time, so one slow handler does not hold every other message
        // behind it. Chosen, not measured (2026-12-09).
        private const int Concurrency = 4;

        // Ids waiting to be sent. A burst past this goes to the sweep instead of holding memory. Chosen, not
        // measured (2026-12-09).
        private const int Capacity = 10_000;

        private readonly Channel<long> _queue = Channel.CreateBounded<long>(
            new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropWrite });

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<OutboxInstantSender<TOutbox>> _logger;

        /// <summary>Creates the sender over the scope factory that gives each send its own scope.</summary>
        public OutboxInstantSender(IServiceScopeFactory scopeFactory, ILogger<OutboxInstantSender<TOutbox>> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        /// <summary>Queues committed messages for the send. Never blocks and never throws.</summary>
        /// <param name="messageIds">The ids of the outbox messages a commit wrote.</param>
        public void Hand(IEnumerable<long> messageIds)
        {
            foreach (long id in messageIds)
                _queue.Writer.TryWrite(id);
        }

        // How many handed ids wait for a send. Tests read it to see what a commit handed over.
        internal int QueuedCount => _queue.Reader.Count;

        /// <inheritdoc/>
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Parallel.ForEachAsync(
                    _queue.Reader.ReadAllAsync(stoppingToken),
                    new ParallelOptions { MaxDegreeOfParallelism = Concurrency, CancellationToken = stoppingToken },
                    async (id, _) => await SendAsync(id));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Shutdown. A message taken and not finished keeps its lease, and the sweep takes it when the lease ends.
            }
        }

        // One failed send must not stop the service, so nothing escapes. A message whose send failed before its
        // bookkeeping is the sweep's.
        private async Task SendAsync(long id)
        {
            try
            {
                using IServiceScope scope = _scopeFactory.CreateScope();
                using IDisposable? principal = scope.ServiceProvider.GetService<ISpiderlyPrincipalAccessor>()?.Push(SpiderlyPrincipal.System);
                await scope.ServiceProvider.GetRequiredService<OutboxMessageSender<TOutbox>>().TrySendAsync(id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Outbox: the instant send of message {MessageId} failed; the sweep sends it.", id);
            }
        }
    }
}
