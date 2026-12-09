using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Services
{
    public class S3PrivateStorageService : IFileManager
    {
        private readonly IAmazonS3 _s3Client;
        private readonly string _bucketName;
        private readonly BlobKeyOptions _blobKeyOptions;

        public S3PrivateStorageService(IAmazonS3 s3Client, IOptions<S3Options> s3Options, IOptions<BlobKeyOptions>? blobKeyOptions = null)
        {
            _blobKeyOptions = blobKeyOptions?.Value ?? BlobKeyOptions.Default;
            _s3Client = s3Client ?? throw new ArgumentNullException(nameof(s3Client));
            _bucketName = s3Options.Value.S3BucketName ?? throw new ArgumentNullException(nameof(S3Options.S3BucketName));
        }

        /// <returns>Newly generated file name (S3 key)</returns>
        public async Task<string> UploadFileAsync(
            string fileName,
            string keyPrefix,
            string objectId,
            Stream content,
            string? descriptiveName = null,
            string? newFileName = null
        )
        {
            if (newFileName == null)
            {
                newFileName = BlobKeyConventions.BuildKey(fileName, keyPrefix, objectId, descriptiveName, _blobKeyOptions);
            }

            var putRequest = new PutObjectRequest
            {
                BucketName = _bucketName,
                Key = newFileName,
                InputStream = content,
                DisablePayloadSigning = true,
            };

            await _s3Client.PutObjectAsync(putRequest);

            return newFileName;
        }

        /// <summary>
        /// Signs a link that lets a browser PUT one file straight to the bucket, valid for
        /// <see cref="UploadLinkLifetime"/>. The link signs the content type and the exact size,
        /// so the bucket refuses a PUT of another type or another size. A presigned PUT cannot
        /// carry a size range: only a POST policy can, and Cloudflare R2 has none (its presigned
        /// URLs page, read 2026-12-09). So the caller checks its own size limit before it signs.
        /// That page names a signed Content-Type as enforced, and says nothing of Content-Length.
        /// R2 checks the signature over every signed header, but no run against R2 has measured it.
        /// </summary>
        /// <param name="key">The object key the PUT writes.</param>
        /// <param name="contentType">The <c>Content-Type</c> the PUT must send, e.g. <c>image/jpeg</c>.</param>
        /// <param name="contentLength">The file's size in bytes: the <c>Content-Length</c> the PUT must send.</param>
        public async Task<string> SignUploadLinkAsync(string key, string contentType, long contentLength)
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            ArgumentException.ThrowIfNullOrEmpty(contentType);
            ArgumentOutOfRangeException.ThrowIfLessThan(contentLength, 1);

            GetPreSignedUrlRequest request = new GetPreSignedUrlRequest
            {
                BucketName = _bucketName,
                Key = key,
                Verb = HttpVerb.PUT,
                ContentType = contentType,
                Expires = DateTime.UtcNow.Add(UploadLinkLifetime),
            };
            request.Headers.ContentLength = contentLength;

            return await _s3Client.GetPreSignedURLAsync(request);
        }

        /// <summary>How long a link from <see cref="SignUploadLinkAsync"/> accepts its PUT.</summary>
        public static readonly TimeSpan UploadLinkLifetime = TimeSpan.FromMinutes(15);

        public async Task DeleteNonActiveBlobs(
            string? activeKey,
            string keyPrefix,
            string objectId)
        {
            // Staged uploads live under _tmp/, not the per-entity folder scanned here.
            if (BlobKeyConventions.IsStagingObjectId(objectId))
                return;

            string prefix = $"{keyPrefix}/{objectId}/";

            ListObjectsV2Request listRequest = new ListObjectsV2Request
            {
                BucketName = _bucketName,
                Prefix = prefix
            };

            ListObjectsV2Response response = await _s3Client.ListObjectsV2Async(listRequest);
            List<S3Object> s3Objects = response.S3Objects ?? [];

            foreach (S3Object obj in s3Objects.Where(o => o.Key != activeKey))
            {
                await _s3Client.DeleteObjectAsync(_bucketName, obj.Key);
            }
        }

        public async Task<string?> GetFileDataAsync(string key)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("S3 key cannot be null or empty.", nameof(key));

            GetObjectRequest getRequest = new GetObjectRequest
            {
                BucketName = _bucketName,
                Key = key
            };

            using var response = await _s3Client.GetObjectAsync(getRequest);
            using var memoryStream = new MemoryStream();
            await response.ResponseStream.CopyToAsync(memoryStream);

            byte[] byteArray = memoryStream.ToArray();
            string base64 = Convert.ToBase64String(byteArray);

            return $"filename={key};base64,{base64}";
        }

        public Task DeleteNonActiveEditorImages(
            List<string> activeImageUrls,
            string keyPrefix,
            string objectId)
        {
            throw new NotImplementedException();
        }

        public async Task<string> MoveBlobToEntityPathAsync(
            string currentKey,
            string keyPrefix,
            string objectId,
            Func<Task<string>>? resolveDescriptiveName = null)
        {
            string? newKey = await BlobKeyConventions.TryBuildPromotedKeyAsync(currentKey, keyPrefix, objectId, resolveDescriptiveName, _blobKeyOptions);

            if (newKey == null)
                return currentKey;

            await _s3Client.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = _bucketName,
                SourceKey = currentKey,
                DestinationBucket = _bucketName,
                DestinationKey = newKey,
            });

            await _s3Client.DeleteObjectAsync(_bucketName, currentKey);

            return newKey;
        }
    }
}
