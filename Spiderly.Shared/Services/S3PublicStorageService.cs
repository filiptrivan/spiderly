using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Interfaces;
using System.Diagnostics.CodeAnalysis;

namespace Spiderly.Shared.Services
{
    public class S3PublicStorageService : IFileManager
    {
        private readonly IAmazonS3 _s3Client;
        private readonly string _bucketName;
        private readonly string _endpoint;
        private readonly ILogger<S3PublicStorageService> _logger;

        public S3PublicStorageService(IAmazonS3 s3Client, ILogger<S3PublicStorageService> logger, IOptions<S3Options> s3Options)
        {
            S3Options s3Settings = s3Options.Value;
            _s3Client = s3Client ?? throw new ArgumentNullException(nameof(s3Client));
            _bucketName = s3Settings.S3BucketName ?? throw new ArgumentNullException(nameof(S3Options.S3BucketName));
            _endpoint = s3Settings.S3PublicEndpoint ?? throw new ArgumentNullException(nameof(S3Options.S3PublicEndpoint));
            _logger = logger;
        }

        /// <inheritdoc/>
        public async Task<string> PutAsync(string key, Stream content)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);

            FileExtensionContentTypeProvider provider = new();
            if (!provider.TryGetContentType(key, out string? contentType))
                contentType = "application/octet-stream";

            await _s3Client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _bucketName,
                Key = key,
                InputStream = content,
                ContentType = contentType,
                DisablePayloadSigning = true, // Essential fix for R2
                Headers = { CacheControl = "public, max-age=31536000, immutable" },
            });

            return BuildUrl(key);
        }

        /// <inheritdoc/>
        public string AddressOf(string key) => BuildUrl(key);

        /// <inheritdoc/>
        public string? KeyOf(string address)
        {
            ArgumentNullException.ThrowIfNull(address);
            string hostPrefix = $"{_endpoint.TrimEnd('/')}/";
            if (!address.StartsWith(hostPrefix, StringComparison.OrdinalIgnoreCase))
                return null;

            string key = address[hostPrefix.Length..];
            return key.Length == 0 || key.Contains('?') || key.Contains('#') ? null : key;
        }

        /// <inheritdoc/>
        public Task<bool> ExistsAsync(string key) => _s3Client.ObjectExistsAsync(_bucketName, key);

        /// <inheritdoc/>
        public async Task DeleteAsync(string address)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(address);
            await _s3Client.DeleteObjectAsync(_bucketName, ExtractS3KeyFromUrl(address));
        }

        public async Task<string?> GetFileDataAsync(string url)
        {
            string key = ExtractS3KeyFromUrl(url);

            if (string.IsNullOrEmpty(key))
            {
                _logger.LogWarning("Extracted S3 key is empty for URL: {Url}", url);
                return null;
            }

            try
            {
                GetObjectRequest getRequest = new GetObjectRequest
                {
                    BucketName = _bucketName,
                    Key = key
                };

                using GetObjectResponse response = await _s3Client.GetObjectAsync(getRequest);
                using MemoryStream memoryStream = new MemoryStream();
                await response.ResponseStream.CopyToAsync(memoryStream);

                byte[] byteArray = memoryStream.ToArray();
                string base64 = Convert.ToBase64String(byteArray);

                return $"filename={key};base64,{base64}";
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                _logger.LogWarning("S3 key not found: {S3Key}", key);
                return null;
            }
        }

        private string BuildUrl(string key) =>
            $"{_endpoint.TrimEnd('/')}/{key}";

        [return: NotNullIfNotNull(nameof(urlOrKey))]
        private string? ExtractS3KeyFromUrl(string? urlOrKey)
        {
            if (urlOrKey?.StartsWith("http") == true)
            {
                Uri uri = new Uri(urlOrKey);
                return uri.AbsolutePath.TrimStart('/');
            }

            return urlOrKey;
        }
    }
}
