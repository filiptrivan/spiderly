using System.Reflection;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Services;

namespace Spiderly.Shared.Tests;

/// <summary>
/// A listing page holds at most 1,000 keys (AmazonS3Extensions). Each cleanup method must read every page,
/// or the keys after the first page stay in the bucket forever (spiderly#526).
/// </summary>
public class S3StorageServicePagingTests
{
    private const string Bucket = "test-bucket";
    private const string Endpoint = "https://media.example.test";
    private const string Prefix = "Product/7/";

    // The active key sits on the second page, so a method that keeps it only by luck of the first page fails.
    private static readonly string[] FirstPage = [$"{Prefix}a.webp", $"{Prefix}b.webp"];
    private static readonly string[] SecondPage = [$"{Prefix}c.webp", $"{Prefix}active.webp"];
    private const string ActiveKey = $"{Prefix}active.webp";

    [Fact]
    public async Task PrivateDeleteNonActiveBlobs_DeletesNonActiveKeysOfEveryPage()
    {
        TwoPageS3Client s3 = TwoPageS3Client.Create(FirstPage, SecondPage);
        S3PrivateStorageService service = new((IAmazonS3)(object)s3, Options.Create(new S3Options { S3BucketName = Bucket }));

        await service.DeleteNonActiveBlobs(ActiveKey, "Product", "7");

        Assert.Equal([$"{Prefix}a.webp", $"{Prefix}b.webp", $"{Prefix}c.webp"], s3.DeletedKeys);
        Assert.Equal([null, TwoPageS3Client.Token], s3.ContinuationTokensAsked);
    }

    [Fact]
    public async Task PublicDeleteNonActiveBlobs_DeletesNonActiveKeysOfEveryPage()
    {
        TwoPageS3Client s3 = TwoPageS3Client.Create(FirstPage, SecondPage);
        S3PublicStorageService service = CreatePublic(s3);

        await service.DeleteNonActiveBlobs($"{Endpoint}/{ActiveKey}", "Product", "7");

        Assert.Equal([$"{Prefix}a.webp", $"{Prefix}b.webp", $"{Prefix}c.webp"], s3.DeletedKeys);
        Assert.Equal([null, TwoPageS3Client.Token], s3.ContinuationTokensAsked);
    }

    [Fact]
    public async Task PublicDeleteNonActiveEditorImages_DeletesNonActiveKeysOfEveryPage()
    {
        TwoPageS3Client s3 = TwoPageS3Client.Create(FirstPage, SecondPage);
        S3PublicStorageService service = CreatePublic(s3);

        // One active image on each page.
        await service.DeleteNonActiveEditorImages([$"{Endpoint}/{Prefix}b.webp", $"{Endpoint}/{ActiveKey}"], "Product", "7");

        Assert.Equal([$"{Prefix}a.webp", $"{Prefix}c.webp"], s3.DeletedKeys);
        Assert.Equal([null, TwoPageS3Client.Token], s3.ContinuationTokensAsked);
    }

    private static S3PublicStorageService CreatePublic(TwoPageS3Client s3) =>
        new((IAmazonS3)(object)s3, NullLogger<S3PublicStorageService>.Instance,
            Options.Create(new S3Options { S3BucketName = Bucket, S3PublicEndpoint = Endpoint }));

    /// <summary>
    /// A fake <see cref="IAmazonS3"/> that lists a prefix in two pages, the first truncated, and records each
    /// deleted key. Any other call throws, so a test sees an unexpected call at once.
    /// </summary>
    public class TwoPageS3Client : DispatchProxy
    {
        internal const string Token = "page-2";

        private string[] _firstPage = [];
        private string[] _secondPage = [];

        internal List<string> DeletedKeys { get; } = [];
        internal List<string?> ContinuationTokensAsked { get; } = [];

        internal static TwoPageS3Client Create(string[] firstPage, string[] secondPage)
        {
            TwoPageS3Client client = (TwoPageS3Client)(object)Create<IAmazonS3, TwoPageS3Client>();
            client._firstPage = firstPage;
            client._secondPage = secondPage;
            return client;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name, args)
            {
                case (nameof(IAmazonS3.ListObjectsV2Async), [ListObjectsV2Request request, ..]):
                    Assert.Equal(Bucket, request.BucketName);
                    Assert.Equal(Prefix, request.Prefix);
                    ContinuationTokensAsked.Add(request.ContinuationToken);
                    return Task.FromResult(request.ContinuationToken switch
                    {
                        null => Page(_firstPage, Token),
                        Token => Page(_secondPage, null),
                        _ => throw new InvalidOperationException($"Unknown continuation token {request.ContinuationToken}."),
                    });

                case (nameof(IAmazonS3.DeleteObjectAsync), [string bucket, string key, ..]):
                    Assert.Equal(Bucket, bucket);
                    DeletedKeys.Add(key);
                    return Task.FromResult(new DeleteObjectResponse());

                case (nameof(IAmazonS3.DeleteObjectAsync), [DeleteObjectRequest request, ..]):
                    Assert.Equal(Bucket, request.BucketName);
                    DeletedKeys.Add(request.Key);
                    return Task.FromResult(new DeleteObjectResponse());

                default:
                    throw new InvalidOperationException($"The fake S3 client got {targetMethod?.Name}.");
            }
        }

        private static ListObjectsV2Response Page(string[] keys, string? nextToken) => new()
        {
            S3Objects = keys.Select(key => new S3Object { Key = key }).ToList(),
            IsTruncated = nextToken != null,
            NextContinuationToken = nextToken,
        };
    }
}
