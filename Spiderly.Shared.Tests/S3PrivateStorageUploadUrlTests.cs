using System.Security.Cryptography;
using System.Text;
using System.Web;
using Amazon.Runtime;
using Amazon.S3;
using Spiderly.Shared.Services;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins <see cref="S3PrivateStorageService.SignUploadUrlAsync"/>. The bucket checks a signed URL
    /// the way <see cref="SigV4Bucket"/> does here. It signs the PUT it receives again, with the
    /// secret key. It refuses the PUT when the two signatures differ. So a PUT passes only when each
    /// signed header carries the value the service signed into the URL.
    /// </summary>
    public class S3PrivateStorageUploadUrlTests
    {
        private const string AccessKey = "test-access-key";
        private const string SecretKey = "test-secret-key";
        private const string Bucket = "warranty-receipts";
        private const string Key = "garancije/_tmp/0b1c/receipt.jpg";
        private const string ContentType = "image/jpeg";
        private const long Size = 48_213;

        [Fact]
        public async Task SignUploadUrl_NamesTheKeyTheContentTypeAndAnExpiry_SignedWithTheServiceBucketSettings()
        {
            Uri url = await SignAsync();
            var query = HttpUtility.ParseQueryString(url.Query);

            Assert.Equal($"/{Bucket}/{Key}", Uri.UnescapeDataString(url.AbsolutePath));
            Assert.StartsWith($"{AccessKey}/", query["X-Amz-Credential"]);
            Assert.Equal("AWS4-HMAC-SHA256", query["X-Amz-Algorithm"]);
            Assert.Equal(["content-length", "content-type", "host"], query["X-Amz-SignedHeaders"]!.Split(';'));
            Assert.InRange(int.Parse(query["X-Amz-Expires"]!), 15 * 60 - 5, 15 * 60);

            Assert.True(SigV4Bucket.AcceptsPut(url, ContentType, Size, SecretKey));
            Assert.False(SigV4Bucket.AcceptsPut(url, ContentType, Size, "another-secret-key"));
        }

        [Fact]
        public async Task SignUploadUrl_RefusesAPutWithAnotherContentType()
        {
            Uri url = await SignAsync();

            Assert.False(SigV4Bucket.AcceptsPut(url, "text/html", Size, SecretKey));
        }

        [Fact]
        public async Task SignUploadUrl_RefusesAPutOfAnotherSize()
        {
            Uri url = await SignAsync();

            Assert.False(SigV4Bucket.AcceptsPut(url, ContentType, 9_000_000, SecretKey));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public async Task SignUploadUrl_RefusesASizeBelowOneByte(long contentLength)
        {
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => CreateService().SignUploadUrlAsync(Key, ContentType, contentLength));
        }

        [Theory]
        [InlineData("", ContentType)]
        [InlineData(Key, "")]
        public async Task SignUploadUrl_RefusesAnEmptyKeyOrContentType(string key, string contentType)
        {
            await Assert.ThrowsAsync<ArgumentException>(
                () => CreateService().SignUploadUrlAsync(key, contentType, Size));
        }

        private static async Task<Uri> SignAsync() =>
            new(await CreateService().SignUploadUrlAsync(Key, ContentType, Size));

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
        /// authentication). It builds the canonical request from the PUT it receives. Then it signs
        /// that request with the secret key.
        /// See https://docs.aws.amazon.com/AmazonS3/latest/API/sigv4-query-string-auth.html
        /// </summary>
        private static class SigV4Bucket
        {
            public static bool AcceptsPut(Uri url, string contentType, long contentLength, string secretKey)
            {
                var query = HttpUtility.ParseQueryString(url.Query);
                Dictionary<string, string> sentHeaders = new()
                {
                    ["content-length"] = contentLength.ToString(),
                    ["content-type"] = contentType,
                    ["host"] = url.Host,
                };

                string[] signedHeaders = query["X-Amz-SignedHeaders"]!.Split(';');
                string canonicalHeaders = string.Concat(signedHeaders.Select(h => $"{h}:{sentHeaders[h]}\n"));
                string canonicalQuery = string.Join("&", query.AllKeys
                    .Where(k => k != "X-Amz-Signature")
                    .OrderBy(k => k, StringComparer.Ordinal)
                    .Select(k => $"{Uri.EscapeDataString(k!)}={Uri.EscapeDataString(query[k]!)}"));

                string canonicalRequest = string.Join("\n",
                    "PUT",
                    url.AbsolutePath,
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
