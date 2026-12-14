namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// Reads a whole stream into a byte array.
    /// </summary>
    public static class StreamBytes
    {
        public static async Task<byte[]> ReadAllBytesAsync(Stream stream)
        {
            stream.Seek(0, SeekOrigin.Begin);

            byte[] bytes;

            using (MemoryStream memoryStream = new())
            {
                await stream.CopyToAsync(memoryStream);
                bytes = memoryStream.ToArray();
            }

            return bytes;
        }
    }
}
