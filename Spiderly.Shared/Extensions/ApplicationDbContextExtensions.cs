using Microsoft.EntityFrameworkCore.Storage;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Extensions
{
    public static class ApplicationDbContextExtensions
    {
        /// <summary>
        /// It could only be 0 or 1 transaction in the stack
        /// 0 - begin the new transaction
        /// 1 - work with the first transaction
        /// </summary>
        private static AsyncLocal<Stack<IDbContextTransaction>?> _transactionStack = new();

        /// <summary>
        /// Explanation why you should use transaction for multiple read operations also: https://stackoverflow.com/questions/308905/should-there-be-a-transaction-for-read-queries
        /// Base isolation level for sql server (and EF) is READ COMMITED
        /// </summary>
        public static async Task<T> WithTransactionAsync<T>(this IApplicationDbContext context, Func<Task<T>> action)
        {
            Stack<IDbContextTransaction> transactionStack = _transactionStack.Value ?? new();
            bool isFirstTransaction = false;
            IDbContextTransaction transaction;

            if (transactionStack.Count == 0)
            {
                transaction = await context.Database.BeginTransactionAsync(); // Start a new transaction if no existing transaction
                transactionStack.Push(transaction);
                _transactionStack.Value = transactionStack;
                isFirstTransaction = true;
            }
            else
            {
                transaction = transactionStack.Peek(); // Use the existing transaction (Peek only reads the last one on the stack)
            }

            try
            {
                T result = await action();

                if (isFirstTransaction)
                {
                    // Loud guard against the "added entities to the tracker but forgot to
                    // SaveChanges before returning" footgun. transaction.CommitAsync() does
                    // NOT flush the change tracker — it only commits the DB transaction —
                    // so silent dropped writes are otherwise possible (e.g. an outbox row
                    // added after the last SaveChangesAsync that never reaches the DB).
                    if (context.ChangeTracker.HasChanges())
                        throw new InvalidOperationException(
                            "WithTransactionAsync: pending tracked changes at commit. " +
                            "Call SaveChangesAsync before returning from the action, or " +
                            "discard/detach the entries you don't intend to persist.");

                    await transaction.CommitAsync();
                }

                return result;
            }
            catch
            {
                if (isFirstTransaction)
                    await transaction.RollbackAsync();

                throw;
            }
            finally
            {
                if (isFirstTransaction)
                {
                    await transaction.DisposeAsync();
                    transactionStack.Pop();
                    _transactionStack.Value = null;
                }
            }
        }

        /// <summary>
        /// Runs <paramref name="action"/> outside the ambient transaction of this async flow, so a
        /// <c>WithTransactionAsync</c> inside it, on another context, opens its own transaction rather than
        /// joining one that belongs to a different context. The ambient transaction is back when it returns.
        /// </summary>
        /// <example>
        /// await ApplicationDbContextExtensions.OutsideAmbientTransactionAsync(() =&gt; scopedService.ValidateAsync(body));
        /// </example>
        public static async Task OutsideAmbientTransactionAsync(Func<Task> action)
        {
            // An AsyncLocal set inside an async method is restored when the method returns.
            _transactionStack.Value = null;
            await action();
        }

        /// <summary>
        /// Overload method for void transactions
        /// </summary>
        public static async Task WithTransactionAsync(this IApplicationDbContext context, Func<Task> action)
        {
            Stack<IDbContextTransaction> transactionStack = _transactionStack.Value ?? new();
            bool isFirstTransaction = false;
            IDbContextTransaction transaction;

            if (transactionStack.Count == 0)
            {
                transaction = await context.Database.BeginTransactionAsync(); // Start a new transaction if no existing transaction
                transactionStack.Push(transaction);
                _transactionStack.Value = transactionStack;
                isFirstTransaction = true;
            }
            else
            {
                transaction = transactionStack.Peek(); // Use the existing transaction (Peek only reads the last one on the stack)
            }

            try
            {
                await action();

                if (isFirstTransaction)
                {
                    // Loud guard against the "added entities to the tracker but forgot to
                    // SaveChanges before returning" footgun. transaction.CommitAsync() does
                    // NOT flush the change tracker — it only commits the DB transaction —
                    // so silent dropped writes are otherwise possible (e.g. an outbox row
                    // added after the last SaveChangesAsync that never reaches the DB).
                    if (context.ChangeTracker.HasChanges())
                        throw new InvalidOperationException(
                            "WithTransactionAsync: pending tracked changes at commit. " +
                            "Call SaveChangesAsync before returning from the action, or " +
                            "discard/detach the entries you don't intend to persist.");

                    await transaction.CommitAsync();
                }
            }
            catch
            {
                if (isFirstTransaction)
                    await transaction.RollbackAsync();

                throw;
            }
            finally
            {
                if (isFirstTransaction)
                {
                    await transaction.DisposeAsync();
                    transactionStack.Pop();
                    _transactionStack.Value = null;
                }
            }
        }
    }
}
