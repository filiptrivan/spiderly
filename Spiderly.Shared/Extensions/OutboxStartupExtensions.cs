using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Jobs;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Registers the transactional outbox over the consumer's outbox entity, and schedules its recurring jobs.
    /// </summary>
    public static class OutboxStartupExtensions
    {
        internal static void SpiderlyAddOutbox(this IServiceCollection services, Type outboxType)
        {
            // Generic over the consumer's concrete outbox entity, so framework code can stage and
            // sweep rows without a compile-time reference to the consumer assembly. Open generics are
            // closed here with the runtime type captured by AddOutbox<TOutbox>().
            services.AddScoped(typeof(IOutbox), typeof(Outbox<>).MakeGenericType(outboxType));

            // Every job SpiderlyUseOutboxRecurringJob schedules, closed over the outbox type so a host that
            // validates its graph at boot judges each one (it cannot judge an open generic registration).
            services.AddScoped(typeof(OutboxDispatcherJob<>).MakeGenericType(outboxType));
            services.AddScoped(typeof(OutboxRetentionJob<>).MakeGenericType(outboxType));
            services.AddScoped(typeof(OutboxHealthJob<>).MakeGenericType(outboxType));

            // The send right after the commit (OutboxInstantSender, one instance as itself and as its hosted
            // service) and its interceptor, which SpiderlyAddDbContext wires in as an ISaveChangesInterceptor.
            services.AddHostedService<OutboxHandlerRegistrationValidator>();
            services.AddScoped(typeof(OutboxMessageSender<>).MakeGenericType(outboxType));
            Type instantSenderType = typeof(OutboxInstantSender<>).MakeGenericType(outboxType);
            services.AddSingleton(instantSenderType);
            services.AddSingleton(typeof(IHostedService), sp => sp.GetRequiredService(instantSenderType));
            services.AddSingleton(typeof(ISaveChangesInterceptor), typeof(OutboxCommitInterceptor<>).MakeGenericType(outboxType));
        }

        /// <summary>
        /// Schedules the recurring outbox jobs for the consumer's outbox entity <typeparamref name="TOutbox"/>: the
        /// dispatcher sweep, plus daily retention (<c>OutboxRetentionJob</c>) and a 5-minute health check
        /// (<c>OutboxHealthJob</c>), all three registered by <c>spiderly.AddOutbox&lt;TOutbox&gt;()</c>. Call in the
        /// Configure phase. Schedules through the container's <see cref="IRecurringJobManager"/>, so it requires
        /// <c>services.AddHangfire(...)</c> (or a registered manager) and writes to the storage the container holds;
        /// tune via <c>OutboxOptions</c>.
        /// </summary>
        /// <param name="app">The application builder, whose services hold the recurring job manager.</param>
        /// <param name="cronExpression">Sweep cadence. Defaults to once a minute; pass a faster (e.g. seconds-based) cron if your Hangfire is configured for it.</param>
        /// <example>
        /// <code>
        /// app.SpiderlyUseOutboxRecurringJob&lt;OutboxMessage&gt;();
        /// </code>
        /// </example>
        public static void SpiderlyUseOutboxRecurringJob<TOutbox>(this IApplicationBuilder app, string? cronExpression = null)
            where TOutbox : class, IOutboxMessage, new()
        {
            IRecurringJobManager jobs = app.ApplicationServices.GetRequiredService<IRecurringJobManager>();

            jobs.AddOrUpdateJob<OutboxDispatcherJob<TOutbox>>(
                "outbox-dispatcher",
                job => job.ProcessAsync(),
                cronExpression ?? Cron.Minutely());

            // Storage hygiene + ops visibility, both generic over TOutbox and tuned via OutboxOptions: retention purges
            // handled rows past the window; health logs an error (→ your alerting) on backlog age / dead-letters.
            jobs.AddOrUpdateJob<OutboxRetentionJob<TOutbox>>(
                "outbox-retention", job => job.PurgeAsync(), Cron.Daily());
            jobs.AddOrUpdateJob<OutboxHealthJob<TOutbox>>(
                "outbox-health", job => job.CheckAsync(), "*/5 * * * *");
        }
    }
}
