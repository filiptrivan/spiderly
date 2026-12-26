using Spiderly.Shared.Attributes;

namespace Spiderly.Shared.Media
{
    /// <summary>The status of an <see cref="Interfaces.IUploadRecord"/>.</summary>
    [SpiderlyEnum]
    public enum UploadStatusCodes
    {
        /// <summary>Put, and no save has written the address yet. The sweep deletes it past its bucket's wait.</summary>
        Pending = 1,

        /// <summary>A save wrote the address, or the sweep found a row that holds it. The sweep never deletes it.</summary>
        Used = 2,
    }
}
