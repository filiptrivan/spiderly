using Amazon.S3;
using Amazon.S3.Model;
using Spiderly.Shared.Helpers;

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

        /// <summary>
        /// Deletes each blob in the entity folder <c>{keyPrefix}/{objectId}/</c> whose key <paramref name="keep"/>
        /// refuses. A staging objectId (an insert) has no entity folder, so it deletes nothing.
        /// </summary>
        /// <remarks>
        /// It reads every page of the listing before it deletes. The AWS ListObjectsV2 reference (read
        /// 2026-12-10) gives at most 1,000 keys in one page, and calls a continuation token "obfuscated and
        /// not a real key", so it does not say that a delete during the listing keeps the next page whole.
        /// </remarks>
        internal static async Task DeleteEntityBlobsExceptAsync(
            this IAmazonS3 s3Client,
            string bucketName,
            string keyPrefix,
            string objectId,
            Func<string, bool> keep)
        {
            // Staged uploads live under _tmp/, not in an entity folder.
            if (BlobKeyConventions.IsStagingObjectId(objectId))
                return;

            ListObjectsV2Request listRequest = new ListObjectsV2Request
            {
                BucketName = bucketName,
                Prefix = $"{keyPrefix}/{objectId}/",
            };

            List<string> staleKeys = [];
            ListObjectsV2Response response;
            do
            {
                response = await s3Client.ListObjectsV2Async(listRequest);
                staleKeys.AddRange((response.S3Objects ?? []).Select(o => o.Key).Where(key => !keep(key)));
                listRequest.ContinuationToken = response.NextContinuationToken;
            }
            while (response.IsTruncated == true);

            foreach (string key in staleKeys)
                await s3Client.DeleteObjectAsync(bucketName, key);
        }
    }
}
