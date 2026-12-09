using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Outbox
{
    /// <summary>
    /// Sends one outbox message: takes it through its lease, runs its handler, and saves the outcome. The one send path
    /// for both senders, the instant sender (<see cref="OutboxInstantSender{TOutbox}"/>) and the minute sweep
    /// (<see cref="OutboxDispatcherJob{TOutbox}"/>).
    ///
    /// <para><b>The lease.</b> A sender takes a message with one atomic update, which sets
    /// <see cref="IOutboxMessage.LeasedUntil"/> only when the message is not sent, is due, and has no live lease. A
    /// message the update does not take belongs to another sender. So the instant sender and the sweep, in one process
    /// or many, never run one message's handler at the same time. The lease (<see cref="LeaseDuration"/>) outlives the
    /// handler's timeout (<see cref="HandlerTimeout"/>), so the message of a crashed sender returns to the sweep when
    /// its lease ends. Delivery stays at least once: a crash after the handler's side effect and before the
    /// bookkeeping save runs the handler again, so every handler is idempotent.</para>
    ///
    /// <para>The handler runs in its own DI scope, so its <see cref="IApplicationDbContext"/> (and any entity it
    /// changes) is isolated from this sender's context. The bookkeeping save writes only the message's own state, never
    /// a failed handler's half-finished writes.</para>
    /// </summary>
    /// <typeparam name="TOutbox">The consumer's <c>[SpiderlyEntity]</c> implementing <see cref="IOutboxMessage"/>.</typeparam>
    public class OutboxMessageSender<TOutbox>
        where TOutbox : class, IOutboxMessage, new()
    {
        /// <summary>How long a taken message stays the sender's. After it, the sweep may take the message again.</summary>
        public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);

        /// <summary>
        /// When the handler's <see cref="CancellationToken"/> cancels. One minute shorter than <see cref="LeaseDuration"/>,
        /// so a handler that honors its token ends, and the bookkeeping save runs, while the lease is still live.
        /// </summary>
        public static readonly TimeSpan HandlerTimeout = LeaseDuration - TimeSpan.FromMinutes(1);

        private const int LastErrorMaxLength = 2000;

        private readonly IApplicationDbContext _context;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<OutboxMessageSender<TOutbox>> _logger;
        private readonly OutboxOptions _options;
        private readonly TimeProvider _timeProvider;

        /// <summary>Creates the sender over a context for the lease and the bookkeeping, and a scope factory that isolates each handler.</summary>
        public OutboxMessageSender(
            IApplicationDbContext context,
            IServiceScopeFactory scopeFactory,
            ILogger<OutboxMessageSender<TOutbox>> logger,
            IOptions<OutboxOptions> options,
            TimeProvider timeProvider)
        {
            _context = context;
            _scopeFactory = scopeFactory;
            _logger = logger;
            _options = options.Value;
            _timeProvider = timeProvider;
        }

        /// <summary>
        /// Takes the message <paramref name="messageId"/> through its lease and sends it. Returns <c>false</c> when the
        /// message was not taken: it is sent, not due, leased by another sender, or not in the database (a rolled-back
        /// write). A handler's failure is not thrown: it is the message's failed try, saved on the row.
        /// </summary>
        /// <param name="messageId">The <see cref="IOutboxMessage.Id"/> of the message to send.</param>
        public async Task<bool> TrySendAsync(long messageId)
        {
            DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
            DateTime leasedUntil = now + LeaseDuration;

            int taken = await _context.DbSet<TOutbox>()
                .Where(x => x.Id == messageId
                    && x.DispatchedAt == null
                    && (x.NextAttemptAt == null || x.NextAttemptAt <= now)
                    && (x.LeasedUntil == null || x.LeasedUntil <= now))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeasedUntil, leasedUntil));

            if (taken == 0)
                return false;

            TOutbox msg = await _context.DbSet<TOutbox>().SingleAsync(x => x.Id == messageId);

            await RunHandlerAsync(msg);

            msg.LeasedUntil = null;
            await PersistAsync(msg);
            return true;
        }

        private async Task RunHandlerAsync(TOutbox msg)
        {
            // Default until the handler is resolved below: when the row's HandlerCode has no registered handler, the
            // send throws before this is set, and the row retries under the default policy.
            OutboxRetryPolicy policy = OutboxRetryPolicy.Default;
            try
            {
                using IServiceScope scope = _scopeFactory.CreateScope();

                // Built for each message by design: handlers are scoped to this message's scope, which isolates each
                // try's DbContext, so their instances cannot be reused across messages.
                Dictionary<string, IOutboxHandler> handlersByCode =
                    BuildHandlerLookup(scope.ServiceProvider.GetServices<IOutboxHandler>());

                if (!handlersByCode.TryGetValue(msg.HandlerCode, out IOutboxHandler? handler))
                    throw new InvalidOperationException(
                        $"No IOutboxHandler registered for HandlerCode '{msg.HandlerCode}'.");

                policy = ResolvePolicy(handler);
                using CancellationTokenSource timeout = new(HandlerTimeout, _timeProvider);
                await handler.HandleAsync(msg.Payload, timeout.Token);
                msg.DispatchedAt = _timeProvider.GetUtcNow().UtcDateTime;
            }
            catch (Exception ex)
            {
                msg.AttemptCount++;
                msg.LastAttemptedAt = _timeProvider.GetUtcNow().UtcDateTime;
                msg.LastError = ex.Message.Length > LastErrorMaxLength
                    ? ex.Message[..LastErrorMaxLength]
                    : ex.Message;

                if (msg.AttemptCount >= policy.MaxAttempts)
                {
                    // Out of tries: NextAttemptAt parks far in the future, so no sender takes the row again, and
                    // AttemptCount stays truthful for the admin view. An Error (→ Sentry) is the signal for a person; an
                    // admin Retry clears NextAttemptAt to requeue the row. Logged once, on the try that reaches the cap.
                    msg.NextAttemptAt = OutboxRetryPolicy.NeverRetry;
                    _logger.LogError(ex,
                        "Outbox message {MessageId} (handler={HandlerCode}) permanently failed after {MaxAttempts} attempts and will not be retried.",
                        msg.Id, msg.HandlerCode, policy.MaxAttempts);
                }
                else
                {
                    // A try the outbox retries is a Warning, not an Error: one vendor blip is no Sentry error.
                    // Exponential backoff defers the next try, so a vendor outage does not burn the cap in minutes.
                    msg.NextAttemptAt = msg.LastAttemptedAt + BackoffDelay(msg.AttemptCount, policy.MaxBackoff);
                    _logger.LogWarning(ex,
                        "Outbox dispatch failed for message {MessageId} (handler={HandlerCode}, attempt={Attempt}); next attempt at {NextAttemptAt:o}",
                        msg.Id, msg.HandlerCode, msg.AttemptCount, msg.NextAttemptAt);
                }
            }
        }

        // A failed save (e.g. a DbUpdateConcurrencyException from an admin Retry or Dismiss during the send) leaves the
        // row as the database holds it, its lease included, so the sweep takes it again when the lease ends.
        private async Task PersistAsync(TOutbox msg)
        {
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Outbox: failed to persist state for message {MessageId}; the sweep takes it again when its lease ends.",
                    msg.Id);
            }
        }

        // Effective retry policy for a handler: an explicit per-handler config override wins; otherwise a handler that
        // declared its own (non-default) policy keeps it; otherwise the global config default, else the framework default.
        private OutboxRetryPolicy ResolvePolicy(IOutboxHandler handler)
        {
            if (_options.Handlers != null
                && _options.Handlers.TryGetValue(handler.Code, out OutboxRetryOptions? perHandler)
                && perHandler != null)
                return Apply(perHandler, handler.RetryPolicy);

            if (handler.RetryPolicy != OutboxRetryPolicy.Default)
                return handler.RetryPolicy;

            return _options.Default != null
                ? Apply(_options.Default, OutboxRetryPolicy.Default)
                : OutboxRetryPolicy.Default;
        }

        // Overlays the configured (nullable) fields onto a fallback policy, so a partial override (e.g. only
        // MaxAttempts) keeps the fallback's other values.
        private static OutboxRetryPolicy Apply(OutboxRetryOptions o, OutboxRetryPolicy fallback) =>
            new(
                o.MaxAttempts ?? fallback.MaxAttempts,
                o.MaxBackoffMinutes is int m ? TimeSpan.FromMinutes(m) : fallback.MaxBackoff);

        // Exponential backoff for the next retry: 1, 2, 4, 8, 16, 32 minutes, then capped at the handler's maxBackoff.
        // attemptCount is the already-incremented count of failed attempts.
        private static TimeSpan BackoffDelay(int attemptCount, TimeSpan maxBackoff)
        {
            double minutes = Math.Min(Math.Pow(2, attemptCount - 1), maxBackoff.TotalMinutes);
            return TimeSpan.FromMinutes(minutes);
        }

        // A duplicate Code is a registration bug: fail loud with the offending code rather than letting ToDictionary
        // throw an opaque "same key" ArgumentException.
        internal static Dictionary<string, IOutboxHandler> BuildHandlerLookup(IEnumerable<IOutboxHandler> handlers)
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
