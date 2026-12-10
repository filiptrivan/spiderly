using Amazon.S3;
using Amazon.S3.Model;

namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// Deletes the objects under one prefix of an S3 bucket, except the ones a caller keeps.
    /// </summary>
    internal static class S3PrefixCleanup
    {
        /// <summary>
        /// Reads every page of the prefix's listing, since S3 and R2 return at most 1000 keys in one page,
        /// and deletes each key that <paramref name="keep"/> refuses.
        /// </summary>
        internal static async Task DeleteObjectsExceptAsync(
            this IAmazonS3 s3Client,
            string bucketName,
            string prefix,
            Func<string, bool> keep)
        {
            ListObjectsV2Request listRequest = new ListObjectsV2Request
            {
                BucketName = bucketName,
                Prefix = prefix,
            };

            ListObjectsV2Response response;
            do
            {
                response = await s3Client.ListObjectsV2Async(listRequest);

                foreach (S3Object obj in response.S3Objects ?? [])
                {
                    if (!keep(obj.Key))
                        await s3Client.DeleteObjectAsync(bucketName, obj.Key);
                }

                // A ContinuationToken lists from the last key the previous page returned, so the deletes
                // above shift nothing on the next page.
                listRequest.ContinuationToken = response.NextContinuationToken;
            }
            while (response.IsTruncated == true);
        }
    }
}
