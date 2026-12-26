using System.Net;
using System.Reflection;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Services;

namespace Spiderly.Shared.Tests;

/// <summary>
/// The one-file members of the S3 storages (the plain put, the HEAD, the delete) send one request for the one key,
/// and a public address is its URL, whose key the delete reads back.
/// </summary>
public class S3StoragePutExistsDeleteTests
{
    private const string Bucket = "test-bucket";
    private const string Endpoint = "https://media.example.test";

    [Fact]
    public async Task The_public_plain_put_sends_the_key_its_content_type_and_the_immutable_cache_and_answers_the_url()
    {
        OneFileS3Client s3 = OneFileS3Client.Create();

        string address = await CreatePublic(s3).PutAsync("Tool/Picture/drill-0123456789abcdef.jpg", new MemoryStream([1]));

        PutObjectRequest put = Assert.Single(s3.Puts);
        Assert.Equal(("Tool/Picture/drill-0123456789abcdef.jpg", "image/jpeg", "public, max-age=31536000, immutable"),
            (put.Key, put.ContentType, put.Headers.CacheControl));
        Assert.Equal($"{Endpoint}/Tool/Picture/drill-0123456789abcdef.jpg", address);
    }

    [Fact]
    public async Task The_public_delete_deletes_the_key_of_its_url()
    {
        OneFileS3Client s3 = OneFileS3Client.Create();

        await CreatePublic(s3).DeleteAsync($"{Endpoint}/Tool/Picture/drill-0123456789abcdef.jpg");

        Assert.Equal(["Tool/Picture/drill-0123456789abcdef.jpg"], s3.DeletedKeys);
    }

    [Fact]
    public async Task The_private_address_is_the_key_and_its_delete_deletes_it()
    {
        OneFileS3Client s3 = OneFileS3Client.Create();
        S3PrivateStorageService service = new((IAmazonS3)(object)s3, Options.Create(new S3Options { S3BucketName = Bucket }));

        string address = await service.PutAsync("Receipt/File/0123456789abcdef.pdf", new MemoryStream([1]));
        await service.DeleteAsync(address);

        Assert.Equal("Receipt/File/0123456789abcdef.pdf", address);
        Assert.Equal([address], s3.DeletedKeys);
    }

    [Fact]
    public async Task Exists_is_true_for_a_key_the_head_finds_and_false_for_a_404()
    {
        OneFileS3Client s3 = OneFileS3Client.Create("Tool/Picture/there.png");
        S3PublicStorageService service = CreatePublic(s3);

        Assert.True(await service.ExistsAsync("Tool/Picture/there.png"));
        Assert.False(await service.ExistsAsync("Tool/Picture/missing.png"));
    }

    [Fact]
    public void KeyOf_reads_the_key_of_an_address_on_its_own_host_and_answers_null_for_another()
    {
        S3PublicStorageService service = CreatePublic(OneFileS3Client.Create());
        S3PrivateStorageService privateService = new((IAmazonS3)(object)OneFileS3Client.Create(), Options.Create(new S3Options { S3BucketName = Bucket }));

        Assert.Equal("Tool/Picture/drill.jpg", service.KeyOf($"{Endpoint}/Tool/Picture/drill.jpg"));
        Assert.Null(service.KeyOf("https://elsewhere.example.test/Tool/Picture/drill.jpg"));
        Assert.Null(service.KeyOf("https://media.example.test.elsewhere.test/Tool/Picture/drill.jpg"));
        Assert.Null(service.KeyOf("Tool/Picture/drill.jpg"));
        Assert.Equal("Receipt/File/scan.pdf", privateService.KeyOf("Receipt/File/scan.pdf"));
        Assert.Null(privateService.KeyOf($"{Endpoint}/Receipt/File/scan.pdf"));
        Assert.Null(privateService.KeyOf("Receipt/../secret.pdf"));
    }

    private static S3PublicStorageService CreatePublic(OneFileS3Client s3) =>
        new((IAmazonS3)(object)s3, NullLogger<S3PublicStorageService>.Instance,
            Options.Create(new S3Options { S3BucketName = Bucket, S3PublicEndpoint = Endpoint }));

    /// <summary>
    /// A fake <see cref="IAmazonS3"/> that records each put and delete and answers a HEAD from the keys it holds. Any
    /// other call throws, so a listing fails the test at once.
    /// </summary>
    public class OneFileS3Client : DispatchProxy
    {
        private HashSet<string> _keys = [];

        internal List<PutObjectRequest> Puts { get; } = [];
        internal List<string> DeletedKeys { get; } = [];

        internal static OneFileS3Client Create(params string[] keys)
        {
            OneFileS3Client client = (OneFileS3Client)(object)Create<IAmazonS3, OneFileS3Client>();
            client._keys = [.. keys];
            return client;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name, args)
            {
                case (nameof(IAmazonS3.PutObjectAsync), [PutObjectRequest request, ..]):
                    Assert.Equal(Bucket, request.BucketName);
                    Puts.Add(request);
                    return Task.FromResult(new PutObjectResponse());

                case (nameof(IAmazonS3.GetObjectMetadataAsync), [string bucket, string key, ..]):
                    Assert.Equal(Bucket, bucket);
                    return _keys.Contains(key)
                        ? Task.FromResult(new GetObjectMetadataResponse())
                        : Task.FromException<GetObjectMetadataResponse>(new AmazonS3Exception("Not Found") { StatusCode = HttpStatusCode.NotFound });

                case (nameof(IAmazonS3.DeleteObjectAsync), [string bucket, string key, ..]):
                    Assert.Equal(Bucket, bucket);
                    DeletedKeys.Add(key);
                    return Task.FromResult(new DeleteObjectResponse());

                default:
                    throw new InvalidOperationException($"The fake S3 client got {targetMethod?.Name}.");
            }
        }
    }
}
