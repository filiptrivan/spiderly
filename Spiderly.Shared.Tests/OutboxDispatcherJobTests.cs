using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Behavior tests for <see cref="OutboxDispatcherJob{TOutbox}"/>, the minute sweep, and the send it shares with the
    /// instant sender (<see cref="OutboxMessageSender{TOutbox}"/>): dispatch by handler code, failure bookkeeping,
    /// backoff, the retry cap, the loud duplicate-code guard, the lease, and the log level of a failed try. Backed by
    /// <see cref="OutboxHarness"/> (a real SQLite database, since the lease is an atomic update); no Hangfire involved
    /// (the job's <c>ProcessAsync</c> is called directly), and the instant sender is never started here.
    /// </summary>
    [Trait("Size", "medium")]
    public class OutboxDispatcherJobTests
    {
        [Fact]
        public async Task Dispatches_pending_row_to_matching_handler()
        {
            RecordingHandler handler = new("Email");
            await using OutboxHarness outbox = new(handler);
            long id = await outbox.SeedAsync("Email", payload: "{\"id\":1}");

            await outbox.SweepAsync();

            Assert.Equal(new[] { "{\"id\":1}" }, handler.ReceivedPayloads);
            TestOutboxMessage row = await outbox.ReadAsync(id);
            Assert.NotNull(row.DispatchedAt);
            Assert.Null(row.LeasedUntil);
        }

        [Fact]
        public async Task Handler_throws_so_row_stays_pending_and_records_error()
        {
            await using OutboxHarness outbox = new(new ThrowingHandler("Email"));
            long id = await outbox.SeedAsync("Email");

            await outbox.SweepAsync();

            TestOutboxMessage row = await outbox.ReadAsync(id);
            Assert.Null(row.DispatchedAt);
            Assert.Equal(1, row.AttemptCount);
            Assert.NotNull(row.LastAttemptedAt);
            Assert.Contains("boom", row.LastError);
            Assert.Null(row.LeasedUntil);
        }

        [Fact]
        public async Task Unknown_handler_code_is_not_dispatched_and_records_error()
        {
            await using OutboxHarness outbox = new(Array.Empty<IOutboxHandler>());
            long id = await outbox.SeedAsync("Missing");

            await outbox.SweepAsync();

            TestOutboxMessage row = await outbox.ReadAsync(id);
            Assert.Null(row.DispatchedAt);
            Assert.Equal(1, row.AttemptCount);
            Assert.Contains("Missing", row.LastError);
        }

        [Fact]
        public async Task Duplicate_handler_codes_fail_the_boot()
        {
            await using OutboxHarness outbox = new(new RecordingHandler("Email"), new ThrowingHandler("Email"));

            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new OutboxHandlerRegistrationValidator(outbox.ScopeFactory).StartAsync(CancellationToken.None));
            Assert.Contains("'Email'", ex.Message);
        }

        [Fact]
        public async Task Unique_handler_codes_pass_the_boot()
        {
            await using OutboxHarness outbox = new(new RecordingHandler("Email"), new ThrowingHandler("Erp"));

            await new OutboxHandlerRegistrationValidator(outbox.ScopeFactory).StartAsync(CancellationToken.None);
        }

        [Fact]
        public async Task Already_dispatched_rows_are_skipped()
        {
            RecordingHandler handler = new("Email");
            await using OutboxHarness outbox = new(handler);
            await outbox.SeedAsync("Email", dispatchedAt: DateTime.UtcNow);

            await outbox.SweepAsync();

            Assert.Empty(handler.ReceivedPayloads);
        }

        [Fact]
        public async Task Rows_scheduled_for_a_future_attempt_are_skipped()
        {
            RecordingHandler handler = new("Email");
            await using OutboxHarness outbox = new(handler);
            // A row mid-backoff (or dead-lettered) carries a future NextAttemptAt; the sweep's time gate skips it.
            await outbox.SeedAsync("Email", attemptCount: 3, nextAttemptAt: DateTime.UtcNow.AddMinutes(5));

            await outbox.SweepAsync();

            Assert.Empty(handler.ReceivedPayloads);
        }

        [Fact]
        public async Task A_backing_off_row_is_dispatched_once_the_registered_clock_reaches_its_next_attempt()
        {
            // Far from the machine's clock, so reading it instead can never pass by coincidence.
            DateTime now = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            FakeTimeProvider clock = new(new DateTimeOffset(now));
            RecordingHandler handler = new("Email");
            await using OutboxHarness outbox = new(clock, null, handler);
            long id = await outbox.SeedAsync("Email", attemptCount: 1, nextAttemptAt: now.AddMinutes(5));

            await outbox.SweepAsync();
            Assert.Empty(handler.ReceivedPayloads);

            clock.Advance(TimeSpan.FromMinutes(5));
            await outbox.SweepAsync();

            Assert.Single(handler.ReceivedPayloads);
            Assert.Equal(now.AddMinutes(5), (await outbox.ReadAsync(id)).DispatchedAt);
        }

        [Fact]
        public async Task Reaching_the_retry_cap_dead_letters_the_row()
        {
            await using OutboxHarness outbox = new(new ThrowingHandler("Email"));
            // One attempt below the default cap; the next failure caps it and parks NextAttemptAt far in the future.
            long id = await outbox.SeedAsync("Email", attemptCount: OutboxRetryPolicy.Default.MaxAttempts - 1);

            await outbox.SweepAsync();

            TestOutboxMessage row = await outbox.ReadAsync(id);
            Assert.Equal(OutboxRetryPolicy.Default.MaxAttempts, row.AttemptCount);
            Assert.Null(row.DispatchedAt);
            Assert.Equal(OutboxRetryPolicy.NeverRetry, row.NextAttemptAt);
        }

        [Fact]
        public async Task Per_handler_config_override_caps_attempts()
        {
            OutboxOptions options = new();
            options.Handlers["Email"] = new OutboxRetryOptions { MaxAttempts = 1 };
            await using OutboxHarness outbox = new(null, options, new ThrowingHandler("Email"));
            long id = await outbox.SeedAsync("Email");

            // Config cap of 1 → the first failure dead-letters immediately, overriding the default (12).
            await outbox.SweepAsync();

            TestOutboxMessage row = await outbox.ReadAsync(id);
            Assert.Equal(1, row.AttemptCount);
            Assert.Equal(OutboxRetryPolicy.NeverRetry, row.NextAttemptAt);
        }

        [Fact]
        public async Task A_live_lease_keeps_the_sweep_off_and_the_sweep_sends_the_row_once_the_lease_ends()
        {
            // A crashed sender: it took the row, and its lease runs to now + 5 min, with no send saved.
            DateTime now = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            FakeTimeProvider clock = new(new DateTimeOffset(now));
            RecordingHandler handler = new("Email");
            await using OutboxHarness outbox = new(clock, null, handler);
            long id = await outbox.SeedAsync("Email", leasedUntil: now + OutboxMessageSender<TestOutboxMessage>.LeaseDuration);

            await outbox.SweepAsync();
            Assert.Empty(handler.ReceivedPayloads);

            clock.Advance(OutboxMessageSender<TestOutboxMessage>.LeaseDuration);
            await outbox.SweepAsync();

            Assert.Single(handler.ReceivedPayloads);
            TestOutboxMessage row = await outbox.ReadAsync(id);
            Assert.NotNull(row.DispatchedAt);
            Assert.Null(row.LeasedUntil);
        }

        [Fact]
        public async Task A_try_the_outbox_retries_logs_a_warning_and_the_try_that_reaches_the_cap_logs_an_error()
        {
            OutboxOptions options = new();
            options.Handlers["Email"] = new OutboxRetryOptions { MaxAttempts = 2 };
            DateTime now = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            FakeTimeProvider clock = new(new DateTimeOffset(now));
            await using OutboxHarness outbox = new(clock, options, new ThrowingHandler("Email"));
            await outbox.SeedAsync("Email");

            await outbox.SweepAsync();
            Assert.Equal(new[] { LogLevel.Warning }, SenderLogLevels(outbox));

            clock.Advance(TimeSpan.FromMinutes(1)); // the first backoff
            await outbox.SweepAsync();
            Assert.Equal(new[] { LogLevel.Warning, LogLevel.Error }, SenderLogLevels(outbox));
        }

        private static LogLevel[] SenderLogLevels(OutboxHarness outbox) => outbox.Logs.Entries
            .Where(e => e.Category.StartsWith("Spiderly.Shared.Outbox.OutboxMessageSender") && e.Level >= LogLevel.Warning)
            .Select(e => e.Level)
            .ToArray();
    }
}
