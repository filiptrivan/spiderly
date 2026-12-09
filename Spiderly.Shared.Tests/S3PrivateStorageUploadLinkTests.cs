using System.Security.Cryptography;
using System.Text;
using System.Web;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Services;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins <see cref="S3PrivateStorageService.SignUploadLinkAsync"/>. The bucket checks a signed link
    /// the way <see cref="SigV4Bucket"/> does here: it signs the PUT it receives again with the
    /// secret key, and refuses the PUT when the two signatures differ. So a PUT passes only when
    /// each signed header carries the value the link was signed with.
    /// </summary>
    public class S3PrivateStorageUploadLinkTests
    {
        private const string AccessKey = "test-access-key";
        private const string SecretKey = "test-secret-key";
        private const string Bucket = "warranty-receipts";
        private const string Key = "garancije/_tmp/0b1c/receipt.jpg";

        [Fact]
        public async Task SignUploadLink_NamesTheKeyTheContentTypeAndAnExpiry_SignedWithTheServiceBucketSettings()
        {
            S3PrivateStorageService service = CreateService();

            Uri link = new(await service.SignUploadLinkAsync(Key, "image/jpeg", 48_213));
            var query = HttpUtility.ParseQueryString(link.Query);

            Assert.Equal($"/{Bucket}/{Key}", Uri.UnescapeDataString(link.AbsolutePath));
            Assert.StartsWith($"{AccessKey}/", query["X-Amz-Credential"]);
            Assert.Equal("AWS4-HMAC-SHA256", query["X-Amz-Algorithm"]);
            Assert.Equal(["content-length", "content-type", "host"], query["X-Amz-SignedHeaders"]!.Split(';'));
            Assert.InRange(int.Parse(query["X-Amz-Expires"]!), 15 * 60 - 5, 15 * 60);

            Assert.True(SigV4Bucket.AcceptsPut(link, "image/jpeg", 48_213, SecretKey));
            Assert.False(SigV4Bucket.AcceptsPut(link, "image/jpeg", 48_213, "another-secret-key"));
        }

        [Fact]
        public async Task SignUploadLink_RefusesAPutWithAnotherContentType()
        {
            S3PrivateStorageService service = CreateService();

            Uri link = new(await service.SignUploadLinkAsync(Key, "image/jpeg", 48_213));

            Assert.False(SigV4Bucket.AcceptsPut(link, "text/html", 48_213, SecretKey));
        }

        [Fact]
        public async Task SignUploadLink_RefusesAPutOfAnotherSize()
        {
            S3PrivateStorageService service = CreateService();

            Uri link = new(await service.SignUploadLinkAsync(Key, "image/jpeg", 48_213));

            Assert.False(SigV4Bucket.AcceptsPut(link, "image/jpeg", 9_000_000, SecretKey));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public async Task SignUploadLink_RefusesASizeBelowOneByte(long contentLength)
        {
            S3PrivateStorageService service = CreateService();

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => service.SignUploadLinkAsync(Key, "image/jpeg", contentLength));
        }

        [Theory]
        [InlineData("", "image/jpeg")]
        [InlineData(Key, "")]
        public async Task SignUploadLink_RefusesAnEmptyKeyOrContentType(string key, string contentType)
        {
            S3PrivateStorageService service = CreateService();

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.SignUploadLinkAsync(key, contentType, 48_213));
        }

        private static S3PrivateStorageService CreateService()
        {
            // The client the configuration docs register for Cloudflare R2.
            AmazonS3Client client = new(
                new BasicAWSCredentials(AccessKey, SecretKey),
                new AmazonS3Config
                {
                    ServiceURL = "https://account-id.r2.cloudflarestorage.com",
                    ForcePathStyle = true,
                    AuthenticationRegion = "auto",
                });

            return new S3PrivateStorageService(client, Microsoft.Extensions.Options.Options.Create(new S3Options { S3BucketName = Bucket }));
        }

        /// <summary>
        /// Checks a presigned PUT as an S3 bucket does (AWS Signature Version 4, query
        /// authentication): it builds the canonical request from the PUT it receives and signs it
        /// with the secret key. See https://docs.aws.amazon.com/AmazonS3/latest/API/sigv4-query-string-auth.html
        /// </summary>
        private static class SigV4Bucket
        {
            public static bool AcceptsPut(Uri link, string contentType, long contentLength, string secretKey)
            {
                var query = HttpUtility.ParseQueryString(link.Query);
                Dictionary<string, string> sentHeaders = new()
                {
                    ["content-length"] = contentLength.ToString(),
                    ["content-type"] = contentType,
                    ["host"] = link.Host,
                };

                string[] signedHeaders = query["X-Amz-SignedHeaders"]!.Split(';');
                string canonicalHeaders = string.Concat(signedHeaders.Select(h => $"{h}:{sentHeaders[h]}\n"));
                string canonicalQuery = string.Join("&", query.AllKeys
                    .Where(k => k != "X-Amz-Signature")
                    .OrderBy(k => k, StringComparer.Ordinal)
                    .Select(k => $"{Uri.EscapeDataString(k!)}={Uri.EscapeDataString(query[k]!)}"));

                string canonicalRequest = string.Join("\n",
                    "PUT",
                    link.AbsolutePath,
                    canonicalQuery,
                    canonicalHeaders,
                    string.Join(";", signedHeaders),
                    "UNSIGNED-PAYLOAD");

                string[] scope = query["X-Amz-Credential"]!.Split('/'); // key/date/region/service/aws4_request
                string stringToSign = string.Join("\n",
                    "AWS4-HMAC-SHA256",
                    query["X-Amz-Date"],
                    string.Join("/", scope.Skip(1)),
                    Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));

                byte[] signingKey = Encoding.UTF8.GetBytes("AWS4" + secretKey);
                foreach (string part in scope.Skip(1))
                    signingKey = HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(part));

                string signature = Hex(HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(stringToSign)));

                return signature == query["X-Amz-Signature"];
            }

            private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
        }
    }
}
