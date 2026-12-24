using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Jobs;
using Spiderly.Shared.Media;

namespace Spiderly.Shared.Extensions
{
    /// <summary>
    /// Registers the media store over the app's Upload record entity, and schedules its nightly sweep.
    /// </summary>
    public static class MediaStoreStartupExtensions
    {
        internal static void SpiderlyAddMediaStore(
            this IServiceCollection services, Type uploadRecordType, Type addressHoldersType, Action<MediaStoreOptions>? configure)
        {
            // TryAdd, so an app that registers its own implementation first keeps it.
            services.TryAddScoped(typeof(IMediaStore), typeof(MediaStore<>).MakeGenericType(uploadRecordType));
            services.TryAddScoped(typeof(IUploadRecords), typeof(UploadRecords<>).MakeGenericType(uploadRecordType));
            // Replace, so the holders function named here wins over the generated default (AddEntityServices) in either order.
            services.Replace(ServiceDescriptor.Scoped(typeof(IMediaAddressHolders), addressHoldersType));
            services.TryAddScoped<MediaSweepJob>();
            services.TryAddSingleton(new MediaStoreRegistration(uploadRecordType));

            services.AddOptions<MediaStoreOptions>();
            if (configure != null)
                services.Configure(configure);
        }

        /// <summary>
        /// Schedules the media store's nightly sweep (<see cref="MediaSweepJob"/>), once a day at 03:00 UTC unless
        /// <paramref name="cronExpression"/> says otherwise. An app that registered no Upload record
        /// (<c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;()</c>) gets no job. Call in the Configure
        /// phase; it needs the container's <see cref="IRecurringJobManager"/>.
        /// </summary>
        /// <example>
        /// <code>
        /// app.SpiderlyUseMediaSweepRecurringJob();
        /// </code>
        /// </example>
        public static void SpiderlyUseMediaSweepRecurringJob(this IApplicationBuilder app, string? cronExpression = null)
        {
            if (app.ApplicationServices.GetService<MediaStoreRegistration>() == null)
                return;

            app.ApplicationServices.GetRequiredService<IRecurringJobManager>()
                .AddOrUpdateJob<MediaSweepJob>("media-sweep", job => job.SweepAsync(), cronExpression ?? Cron.Daily(3));
        }
    }

    /// <summary>The mark that the app registered an Upload record, so the sweep has a table to read.</summary>
    internal sealed record MediaStoreRegistration(Type UploadRecordType);
}
