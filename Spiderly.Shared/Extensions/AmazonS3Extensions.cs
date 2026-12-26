using Amazon.S3;

namespace Spiderly.Shared.Extensions
{
    internal static class AmazonS3Extensions
    {
        /// <summary>Whether an object is at <paramref name="key"/>, by one HEAD (GetObjectMetadata).</summary>
        internal static async Task<bool> ObjectExistsAsync(this IAmazonS3 s3Client, string bucketName, string key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            try
            {
                await s3Client.GetObjectMetadataAsync(bucketName, key);
                return true;
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return false;
            }
        }
    }
}
