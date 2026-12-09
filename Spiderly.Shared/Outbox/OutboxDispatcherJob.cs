using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Jobs;

namespace Spiderly.Shared.Outbox
{
    /// <summary>
    /// The minute sweep, the outbox's backstop. <see cref="OutboxInstantSender{TOutbox}"/> sends each message right after
    /// its commit; the sweep sends what that missed: a retry whose backoff ended, a message staged before a restart, the
    /// message of a crashed sender whose lease ended, and a message whose commit the instant sender never saw.
    /// Generic over the consumer's concrete outbox entity <typeparamref name="TOutbox"/>; scheduled by
    /// <c>SpiderlyUseOutboxRecurringJob&lt;TOutbox&gt;()</c>.
    ///
    /// <para>Each message goes through <see cref="OutboxMessageSender{TOutbox}.TrySendAsync"/> in its own DI scope, so
    /// the sweep takes a message through its lease exactly as the instant sender does, and skips a message the other
    /// sender holds.</para>
    ///
    /// <para><c>[AutomaticRetry(Attempts = 0)]</c>: retry lives on the row (<see cref="IOutboxMessage.AttemptCount"/>,
    /// <see cref="IOutboxMessage.NextAttemptAt"/>) plus the recurring schedule; a recurring job that also retried would
    /// multiply runs. <c>[DisableConcurrentExecution]</c>: the lease alone keeps one sender per message, so the lock only
    /// stops an overrunning tick from starting a second sweep over the same batch. Its timeout is generous: a tick waits
    /// for the running sweep instead of failing, and only a sweep stuck past it fails, a real "outbox is wedged"
    /// signal.</para>
    /// </summary>
    /// <typeparam name="TOutbox">The consumer's <c>[SpiderlyEntity]</c> implementing <see cref="IOutboxMessage"/>.</typeparam>
    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 10 * 60)]
    public class OutboxDispatcherJob<TOutbox> : ISpiderlyJob
        where TOutbox : class, IOutboxMessage, new()
    {
        private const int BatchSize = 100;

        private readonly IApplicationDbContext _context;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<OutboxDispatcherJob<TOutbox>> _logger;
        private readonly TimeProvider _timeProvider;

        /// <summary>Creates the sweep over the job-scoped context, a scope factory that isolates each send, and the app's clock.</summary>
        public OutboxDispatcherJob(
            IApplicationDbContext context,
            IServiceScopeFactory scopeFactory,
            ILogger<OutboxDispatcherJob<TOutbox>> logger,
            TimeProvider timeProvider)
        {
            _context = context;
            _scopeFactory = scopeFactory;
            _logger = logger;
            _timeProvider = timeProvider;
        }

        /// <summary>Reads a batch of due messages with no live lease (oldest first) and sends each through its lease.</summary>
        public async Task ProcessAsync()
        {
            // A message out of tries parks NextAttemptAt at NeverRetry, so the time gate is the one eligibility filter.
            // TrySendAsync's atomic update repeats the lease filter, and that update is the one that counts.
            DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
            List<long> due = await _context.DbSet<TOutbox>()
                .Where(x => x.DispatchedAt == null
                    && (x.NextAttemptAt == null || x.NextAttemptAt <= now)
                    && (x.LeasedUntil == null || x.LeasedUntil <= now))
                .OrderBy(x => x.CreatedAt)
                .Select(x => x.Id)
                .Take(BatchSize)
                .ToListAsync();

            if (due.Count == 0)
                return;

            _logger.LogDebug("Outbox sweep: {Count} pending messages", due.Count);

            // Validate handler registration once, up front, so a duplicate Code fails loud (propagates out of the
            // sweep) instead of being saved as each message's failed try.
            using (IServiceScope validationScope = _scopeFactory.CreateScope())
                OutboxMessageSender<TOutbox>.BuildHandlerLookup(validationScope.ServiceProvider.GetServices<IOutboxHandler>());

            foreach (long id in due)
            {
                using IServiceScope scope = _scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<OutboxMessageSender<TOutbox>>().TrySendAsync(id);
            }
        }
    }
}
