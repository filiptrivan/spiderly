using Hangfire;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Jobs;

namespace Spiderly.Shared.Media
{
    /// <summary>
    /// The nightly sweep of the media store (<see cref="IMediaStore.SweepAsync"/>), scheduled by
    /// <c>app.SpiderlyUseMediaSweepRecurringJob()</c>. <c>[AutomaticRetry(Attempts = 0)]</c>: the next night is the
    /// retry, and a record it did not reach waits for it.
    /// </summary>
    [AutomaticRetry(Attempts = 0)]
    public sealed class MediaSweepJob : ISpiderlyJob
    {
        private readonly IMediaStore _mediaStore;

        /// <summary>Creates the job over the job scope's media store.</summary>
        public MediaSweepJob(IMediaStore mediaStore) => _mediaStore = mediaStore;

        /// <summary>Runs the sweep.</summary>
        public Task SweepAsync() => _mediaStore.SweepAsync();
    }
}
