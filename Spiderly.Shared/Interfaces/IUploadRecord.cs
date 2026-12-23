using Spiderly.Shared.Media;

namespace Spiderly.Shared.Interfaces
{
    /// <summary>
    /// The Upload record: one row for each address the media store put (<see cref="IMediaStore.PutAsync"/>). The app
    /// declares the entity (a <c>[SpiderlyEntity]</c> implementing this interface, with a unique index on
    /// <see cref="Address"/>) and registers it once with <c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;()</c>,
    /// as it declares its outbox entity (<see cref="IOutboxMessage"/>). Spiderly writes it: Put writes
    /// <see cref="UploadStatusCodes.Pending"/>, a save sets <see cref="UploadStatusCodes.Used"/>, and the nightly sweep
    /// (<see cref="MediaSweepJob"/>) deletes a record and its file that stay pending past their bucket's wait.
    /// </summary>
    public interface IUploadRecord
    {
        /// <summary>The address a row stores (<see cref="IFileManager.AddressOf"/>). Unique.</summary>
        string Address { get; set; }

        /// <summary>The lower-case hex SHA-256 of the stored bytes, all 64 characters.</summary>
        string Hash { get; set; }

        /// <summary>The bucket the file is in (<see cref="MediaColumn.Bucket"/>), which picks its wait.</summary>
        string Bucket { get; set; }

        /// <summary>The principal that put the file (<c>SpiderlyPrincipal.PrincipalId</c>), or null for an anonymous caller or a job.</summary>
        long? UploadedBy { get; set; }

        /// <summary>When Put wrote the record, in UTC. The sweep counts the bucket's wait from it.</summary>
        DateTime UploadedAt { get; set; }

        /// <summary>Pending until a save writes the address, then used.</summary>
        UploadStatusCodes Status { get; set; }
    }
}
