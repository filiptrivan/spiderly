using Microsoft.EntityFrameworkCore;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Media
{
    /// <summary>
    /// The save's reads and writes of the app's Upload records (<see cref="IUploadRecord"/>), on the request's
    /// context, so a mark joins the save's transaction. Registered by <c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;()</c>;
    /// an app without it has no records, and <see cref="SaveFileStep"/> then marks nothing.
    /// </summary>
    internal interface IUploadRecords
    {
        /// <summary>Whether an Upload record holds <paramref name="address"/>.</summary>
        Task<bool> ExistsAsync(string address, CancellationToken cancellationToken);

        /// <summary>Sets each record of <paramref name="addresses"/> used. An address with no record changes nothing.</summary>
        Task MarkUsedAsync(IReadOnlyCollection<string> addresses, CancellationToken cancellationToken);

        /// <summary>Deletes the record of <paramref name="address"/>, if it has one.</summary>
        Task DeleteAsync(string address, CancellationToken cancellationToken);
    }

    internal sealed class UploadRecords<TUploadRecord>(IApplicationDbContext context) : IUploadRecords
        where TUploadRecord : class, IUploadRecord
    {
        public Task<bool> ExistsAsync(string address, CancellationToken cancellationToken) =>
            context.DbSet<TUploadRecord>().AnyAsync(record => record.Address == address, cancellationToken);

        public Task MarkUsedAsync(IReadOnlyCollection<string> addresses, CancellationToken cancellationToken) =>
            context.DbSet<TUploadRecord>()
                .Where(record => addresses.Contains(record.Address) && record.Status != UploadStatusCodes.Used)
                .ExecuteUpdateAsync(set => set.SetProperty(record => record.Status, UploadStatusCodes.Used), cancellationToken);

        public Task DeleteAsync(string address, CancellationToken cancellationToken) =>
            context.DbSet<TUploadRecord>()
                .Where(record => record.Address == address)
                .ExecuteDeleteAsync(cancellationToken);
    }
}
