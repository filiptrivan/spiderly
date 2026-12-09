using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Outbox
{
    /// <summary>
    /// Notes each outbox message a save inserts, and after the commit hands their ids to
    /// <see cref="OutboxInstantSender{TOutbox}"/>. The producer's interface does not change: a producer stages a message
    /// on the context (<see cref="IOutbox.Enqueue"/>), and it commits with the business write.
    ///
    /// <list type="bullet">
    /// <item><description>A save with no explicit transaction commits in its own, so the ids go at once.</description></item>
    /// <item><description>A save inside an explicit transaction (<c>WithTransactionAsync</c>, <c>BeginTransaction</c>)
    /// holds the ids until that transaction commits. A rollback drops them, so a rolled-back message is never sent.</description></item>
    /// <item><description>A save on a <c>UseTransaction</c> of an outside <see cref="DbTransaction"/> hands nothing,
    /// since EF does not see that commit; the minute sweep sends its messages.</description></item>
    /// <item><description>A save inside an ambient <see cref="System.Transactions.TransactionScope"/> looks like a save
    /// with no transaction, so the ids go before the scope commits. The sender then finds no committed row and takes
    /// nothing, and the minute sweep sends the message. Spiderly's own seam is <c>WithTransactionAsync</c>.</description></item>
    /// </list>
    ///
    /// <para>A singleton shared by every context, so each context's notes live in a <see cref="ConditionalWeakTable{TKey, TValue}"/>
    /// keyed by the context, which a context uses from one thread at a time. Registered by <c>spiderly.AddOutbox&lt;TOutbox&gt;()</c>
    /// as an <see cref="ISaveChangesInterceptor"/>; EF calls its <see cref="IDbTransactionInterceptor"/> half too.</para>
    /// </summary>
    /// <typeparam name="TOutbox">The consumer's <c>[SpiderlyEntity]</c> implementing <see cref="IOutboxMessage"/>.</typeparam>
    public class OutboxCommitInterceptor<TOutbox> : SaveChangesInterceptor, IDbTransactionInterceptor
        where TOutbox : class, IOutboxMessage, new()
    {
        private readonly ConditionalWeakTable<DbContext, Notes> _notes = new();
        private readonly OutboxInstantSender<TOutbox> _sender;

        /// <summary>Creates the interceptor over the sender it hands committed ids to.</summary>
        public OutboxCommitInterceptor(OutboxInstantSender<TOutbox> sender)
        {
            _sender = sender;
        }

        /// <inheritdoc/>
        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            NoteInserts(eventData.Context);
            return result;
        }

        /// <inheritdoc/>
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            NoteInserts(eventData.Context);
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            AfterSave(eventData.Context);
            return result;
        }

        /// <inheritdoc/>
        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            AfterSave(eventData.Context);
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public override void SaveChangesFailed(DbContextErrorEventData eventData)
            => ForgetInserts(eventData.Context);

        /// <inheritdoc/>
        public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            ForgetInserts(eventData.Context);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
        {
            DropUncommitted(eventData.Context);
            return result;
        }

        /// <inheritdoc/>
        public ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
        {
            DropUncommitted(eventData.Context);
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
            => HandCommitted(eventData.Context);

        /// <inheritdoc/>
        public Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            HandCommitted(eventData.Context);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
            => DropUncommitted(eventData.Context);

        /// <inheritdoc/>
        public Task TransactionRolledBackAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            DropUncommitted(eventData.Context);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
            => DropUncommitted(eventData.Context);

        /// <inheritdoc/>
        public Task TransactionFailedAsync(
            DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            DropUncommitted(eventData.Context);
            return Task.CompletedTask;
        }

        // Before the save: the messages it inserts, which get their ids during the save. Kept across saves until a
        // save completes, so a nested save (the integration-event harvest saves inside SavedChanges) adds to them.
        private void NoteInserts(DbContext? context)
        {
            if (context == null)
                return;

            ChangeTracker tracker = context.ChangeTracker;

            // DetectChanges is not needed: IOutbox.Enqueue Adds the row, which marks it Added at once. Without this,
            // Entries<T>() would run a full DetectChanges on every save in the app, nearly all of them with no message.
            bool autoDetect = tracker.AutoDetectChangesEnabled;
            tracker.AutoDetectChangesEnabled = false;
            try
            {
                Notes? notes = null;
                foreach (EntityEntry<TOutbox> entry in tracker.Entries<TOutbox>())
                    if (entry.State == EntityState.Added)
                        (notes ??= _notes.GetOrCreateValue(context)).Inserts.Add(entry.Entity);
            }
            finally
            {
                tracker.AutoDetectChangesEnabled = autoDetect;
            }
        }

        // After the save the inserted messages have ids. Outside an explicit transaction the save has committed, so
        // they go now; inside one they wait for its commit.
        private void AfterSave(DbContext? context)
        {
            if (context == null || !_notes.TryGetValue(context, out Notes? notes) || notes.Inserts.Count == 0)
                return;

            notes.Uncommitted.AddRange(notes.Inserts.Select(x => x.Id));
            notes.Inserts.Clear();

            if (context.Database.CurrentTransaction == null)
                HandCommitted(context);
        }

        private void HandCommitted(DbContext? context)
        {
            if (context == null || !_notes.TryGetValue(context, out Notes? notes) || notes.Uncommitted.Count == 0)
                return;

            _sender.Hand(notes.Uncommitted.ToArray());
            notes.Uncommitted.Clear();
        }

        private void ForgetInserts(DbContext? context)
        {
            if (context != null && _notes.TryGetValue(context, out Notes? notes))
                notes.Inserts.Clear();
        }

        // A transaction's start, rollback or failure. It leaves Inserts alone: the implicit transaction a save opens
        // starts between that save's SavingChanges and SavedChanges, and a failed save clears its own (ForgetInserts).
        private void DropUncommitted(DbContext? context)
        {
            if (context != null && _notes.TryGetValue(context, out Notes? notes))
                notes.Uncommitted.Clear();
        }

        // One context's notes: the messages its next save inserts, and the ids saved and not yet committed.
        private sealed class Notes
        {
            public HashSet<TOutbox> Inserts { get; } = new(ReferenceEqualityComparer.Instance);
            public List<long> Uncommitted { get; } = new();
        }
    }
}
