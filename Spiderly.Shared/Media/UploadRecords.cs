using Microsoft.EntityFrameworkCore;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Exceptions;

namespace Spiderly.Shared.Media
{
    /// <summary>
    /// The reads and writes of the app's Upload records (<see cref="IUploadRecord"/>), on one context: the media store's
    /// put and sweep, and the save's file step (<see cref="SaveFileStep"/>), whose marks join the save's transaction.
    /// Registered by <c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;()</c>; an app without it has no
    /// records, and <see cref="SaveFileStep"/> then marks nothing.
    /// </summary>
    internal interface IUploadRecords
    {
        /// <summary>Whether an Upload record holds <paramref name="address"/>.</summary>
        Task<bool> ExistsAsync(string address, CancellationToken cancellationToken);

        /// <summary>Sets each record of <paramref name="addresses"/> used. An address with no record changes nothing.</summary>
        Task MarkUsedAsync(IReadOnlyCollection<string> addresses, CancellationToken cancellationToken);

        /// <summary>
        /// Deletes the record of <paramref name="address"/> first, then its file, so a Put of the same bytes after the
        /// claim writes a new record. When the file's delete fails, the record is written back, so no file is left
        /// without a record, which only a listing could find. An address with no record gets its file deleted.
        /// </summary>
        /// <param name="storage">The storage of the file.</param>
        /// <param name="address">The address of the file.</param>
        /// <param name="onlyPending">Delete only while the record is pending: a save that marked it used since the
        /// caller read it keeps its file. An address with no record is then kept too.</param>
        /// <param name="cancellationToken">Cancels the delete.</param>
        /// <returns>Whether the file was deleted.</returns>
        Task<bool> DeleteWithFileAsync(IFileManager storage, string address, bool onlyPending, CancellationToken cancellationToken);

        /// <summary>
        /// Writes a pending record of <paramref name="address"/>. A record that a parallel Put of the same bytes and
        /// name wrote first stands, and this one is dropped.
        /// </summary>
        Task AddPendingAsync(string address, string hash, string bucket, long? uploadedBy, DateTime uploadedAt, CancellationToken cancellationToken);

        /// <summary>The addresses of <paramref name="bucket"/> whose records are pending since before <paramref name="cutoff"/>.</summary>
        Task<List<string>> PendingBeforeAsync(string bucket, DateTime cutoff, CancellationToken cancellationToken);
    }

    internal sealed class UploadRecords<TUploadRecord>(IApplicationDbContext context) : IUploadRecords
        where TUploadRecord : class, IUploadRecord, new()
    {
        public async Task AddPendingAsync(string address, string hash, string bucket, long? uploadedBy, DateTime uploadedAt, CancellationToken cancellationToken)
        {
            TUploadRecord record = new()
            {
                Address = address,
                Hash = hash,
                Bucket = bucket,
                UploadedBy = uploadedBy,
                UploadedAt = uploadedAt,
                Status = UploadStatusCodes.Pending,
            };
            context.DbSet<TUploadRecord>().Add(record);

            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (UniqueViolation.Is(ex))
            {
                // A second Put of the same bytes and name raced this one, and its record stands.
                context.DbSet<TUploadRecord>().Entry(record).State = EntityState.Detached;
            }
        }

        public Task<List<string>> PendingBeforeAsync(string bucket, DateTime cutoff, CancellationToken cancellationToken) =>
            context.DbSet<TUploadRecord>()
                .AsNoTracking()
                .Where(record => record.Bucket == bucket && record.Status == UploadStatusCodes.Pending && record.UploadedAt < cutoff)
                .Select(record => record.Address)
                .ToListAsync(cancellationToken);

        public Task<bool> ExistsAsync(string address, CancellationToken cancellationToken) =>
            context.DbSet<TUploadRecord>().AnyAsync(record => record.Address == address, cancellationToken);

        public Task MarkUsedAsync(IReadOnlyCollection<string> addresses, CancellationToken cancellationToken) =>
            context.DbSet<TUploadRecord>()
                .Where(record => addresses.Contains(record.Address) && record.Status != UploadStatusCodes.Used)
                .ExecuteUpdateAsync(set => set.SetProperty(record => record.Status, UploadStatusCodes.Used), cancellationToken);

        public async Task<bool> DeleteWithFileAsync(IFileManager storage, string address, bool onlyPending, CancellationToken cancellationToken)
        {
            TUploadRecord? record = await context.DbSet<TUploadRecord>()
                .AsNoTracking()
                .FirstOrDefaultAsync(found => found.Address == address, cancellationToken);

            if (record == null && onlyPending)
                return false;

            if (record != null)
            {
                int claimed = await context.DbSet<TUploadRecord>()
                    .Where(found => found.Address == address && (!onlyPending || found.Status == UploadStatusCodes.Pending))
                    .ExecuteDeleteAsync(cancellationToken);
                if (claimed == 0)
                    return false;
            }

            try
            {
                await storage.DeleteAsync(address);
            }
            catch
            {
                if (record != null)
                {
                    context.DbSet<TUploadRecord>().Add(record);
                    await context.SaveChangesAsync(CancellationToken.None);
                    context.ChangeTracker.Clear();
                }

                throw;
            }

            return true;
        }
    }
}
