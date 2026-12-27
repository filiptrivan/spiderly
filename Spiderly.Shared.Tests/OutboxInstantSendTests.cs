using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Outbox;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// The send right after the commit: <see cref="OutboxCommitInterceptor{TOutbox}"/>
    /// hands each committed message to <see cref="OutboxInstantSender{TOutbox}"/>, which sends it with no sweep run; a
    /// rollback hands nothing; an explicit transaction hands only at its commit; and the lease keeps the instant sender
    /// and the sweep from both running one message's handler. Over <see cref="OutboxHarness"/>, a real SQLite database.
    /// </summary>
    [Trait("Size", "medium")]
    public class OutboxInstantSendTests
    {
        [Fact]
        public void AddOutbox_wires_the_commit_interceptor_the_one_instant_sender_and_the_handler_code_check()
        {
            ServiceCollection services = new();
            services.AddLogging();
            SpiderlyTestApp.AddSpiderly(services, spiderly => spiderly.AddOutbox<TestOutboxMessage>());
            using ServiceProvider provider = services.BuildServiceProvider();

            Assert.Contains(provider.GetServices<ISaveChangesInterceptor>(), i => i is OutboxCommitInterceptor<TestOutboxMessage>);
            Assert.Contains(provider.GetRequiredService<OutboxInstantSender<TestOutboxMessage>>(), provider.GetServices<IHostedService>());
            Assert.Contains(provider.GetServices<IHostedService>(), s => s is OutboxHandlerRegistrationValidator);
            using IServiceScope scope = provider.CreateScope();
            Assert.NotNull(scope.ServiceProvider.GetService<OutboxMessageSender<TestOutboxMessage>>());
        }

        [Fact]
        public async Task A_staged_and_committed_message_reaches_its_handler_with_no_sweep_run()
        {
            RecordingHandler handler = new("Email");
            await using OutboxHarness outbox = new(handler);
            await outbox.StartInstantSenderAsync();

            long id = await outbox.CommitAsync("Email", new { orderId = 7 });

            TestOutboxMessage row = await outbox.WaitUntilSentAsync(id);
            Assert.Equal(new[] { "{\"orderId\":7}" }, handler.ReceivedPayloads);
            Assert.Null(row.LeasedUntil);
        }

        [Fact]
        public async Task A_message_staged_in_a_transaction_that_rolls_back_is_never_handed_over()
        {
            RecordingHandler handler = new("Email");
            await using OutboxHarness outbox = new(handler);

            using (IServiceScope scope = outbox.CreateScope())
            {
                IApplicationDbContext context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
                scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue("Email", new { });
                await context.SaveChangesAsync();
                await transaction.RollbackAsync();
            }

            Assert.Equal(0, outbox.InstantSender.QueuedCount);

            // The sender then runs, and the sweep too: nothing reaches the handler.
            await outbox.StartInstantSenderAsync();
            await outbox.SweepAsync();
            Assert.Empty(handler.ReceivedPayloads);
        }

        [Fact]
        public async Task A_message_staged_in_WithTransactionAsync_that_throws_is_never_handed_over()
        {
            await using OutboxHarness outbox = new(new RecordingHandler("Email"));

            using IServiceScope scope = outbox.CreateScope();
            IApplicationDbContext context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.WithTransactionAsync(async () =>
            {
                scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue("Email", new { });
                await context.SaveChangesAsync();
                throw new InvalidOperationException("the business write fails after the stage");
            }));

            Assert.Equal(0, outbox.InstantSender.QueuedCount);
        }

        [Fact]
        public async Task A_message_staged_in_an_explicit_transaction_reaches_its_handler_only_after_the_commit()
        {
            RecordingHandler handler = new("Email");
            await using OutboxHarness outbox = new(handler);
            await outbox.StartInstantSenderAsync();

            using IServiceScope scope = outbox.CreateScope();
            IApplicationDbContext context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
            scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue("Email", new { });
            await context.SaveChangesAsync();
            // A second save inside the same transaction: the first message still waits for the commit.
            scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue("Email", new { });
            await context.SaveChangesAsync();

            Assert.Equal(0, outbox.InstantSender.QueuedCount);
            Assert.Empty(handler.ReceivedPayloads);

            await transaction.CommitAsync();
            await transaction.DisposeAsync();

            long[] ids = await context.DbSet<TestOutboxMessage>().Select(x => x.Id).ToArrayAsync();
            Assert.Equal(2, ids.Length);
            foreach (long id in ids)
                await outbox.WaitUntilSentAsync(id);
            Assert.Equal(2, handler.ReceivedPayloads.Count);
        }

        [Fact]
        public async Task When_the_instant_sender_and_a_sweep_race_on_one_message_its_handler_runs_once()
        {
            // The handler holds the instant send open, so the sweep runs while the instant sender holds the lease.
            RecordingHandler handler = new("Email") { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            await using OutboxHarness outbox = new(handler);
            await outbox.StartInstantSenderAsync();

            long id = await outbox.CommitAsync("Email");
            await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            await outbox.SweepAsync();
            using (IServiceScope scope = outbox.CreateScope())
                Assert.False(await scope.ServiceProvider.GetRequiredService<OutboxMessageSender<TestOutboxMessage>>().TrySendAsync(id));

            handler.Gate.SetResult();
            await outbox.WaitUntilSentAsync(id);
            await outbox.SweepAsync();

            Assert.Single(handler.ReceivedPayloads);
        }
    }
}
