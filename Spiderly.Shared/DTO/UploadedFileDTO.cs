namespace Spiderly.Shared.DTO
{
    /// <summary>
    /// The answer of a generated upload (<c>Upload{Property}For{Entity}</c> and <c>Upload{Property}ImageFor{Entity}</c>):
    /// the address the media store put the file at, and the picture's size. A save writes the address in its column; an
    /// editor writes the size onto the inserted &lt;img&gt;, so a page reserves its box and does not shift.
    /// </summary>
    public class UploadedFileDTO
    {
        /// <summary>
        /// The address a row stores: a URL for a public bucket, the key for a private bucket or the disk. A dry run
        /// answers the address a real upload of the same bytes and name gets.
        /// </summary>
        public string Url { get; set; } = null!;

        /// <summary>The picture's width in pixels, or null for a file that is no raster picture.</summary>
        public int? Width { get; set; }

        /// <summary>The picture's height in pixels, or null for a file that is no raster picture.</summary>
        public int? Height { get; set; }
    }
}
