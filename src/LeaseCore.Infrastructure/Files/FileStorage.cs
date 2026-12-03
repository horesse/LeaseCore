using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace LeaseCore.Infrastructure.Files;

/// <summary>Connection to the S3-compatible storage (RustFS), section <c>Storage</c> of the configuration.</summary>
public sealed class FileStorageOptions
{
    public const string Section = "Storage";

    public string Bucket { get; set; } = "leasecore";

    public string? ServiceUrl { get; set; }

    public string? AccessKey { get; set; }

    public string? SecretKey { get; set; }
}

/// <summary>
/// CMN-2: file contents in RustFS by key. Who owns a file, its name and type are kept by the owning entity in its
/// module's schema; the storage only knows keys.
/// </summary>
public interface IFileStorage
{
    Task PutAsync(string key, Stream content, string contentType, CancellationToken ct);

    /// <summary>The content as a stream to copy to the response; the caller disposes it.</summary>
    Task<Stream> OpenAsync(string key, CancellationToken ct);

    Task DeleteAsync(string key, CancellationToken ct);

}

internal sealed class S3FileStorage(IOptions<FileStorageOptions> options) : IFileStorage, IDisposable
{
    private readonly SemaphoreSlim _bucketLock = new(1, 1);
    private readonly Lazy<AmazonS3Client> _storage = new(() => CreateClient(options.Value));
    private bool _ready;

    private string Bucket => options.Value.Bucket;
    private AmazonS3Client Client => _storage.Value;

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        await Client.PutObjectAsync(
            new PutObjectRequest { BucketName = Bucket, Key = key, InputStream = content, ContentType = contentType, AutoCloseStream = false },
            ct);
    }

    public async Task<Stream> OpenAsync(string key, CancellationToken ct)
    {
        var response = await Client.GetObjectAsync(Bucket, key, ct);
        return response.ResponseStream;
    }

    public async Task DeleteAsync(string key, CancellationToken ct) =>
        await Client.DeleteObjectAsync(Bucket, key, ct);

    public void Dispose()
    {
        if (_storage.IsValueCreated)
        {
            Client.Dispose();
        }

        _bucketLock.Dispose();
    }

    private async Task EnsureBucketAsync(CancellationToken ct)
    {
        await _bucketLock.WaitAsync(ct);
        try
        {
            if (!_ready)
            {
                await EnsureBucketAsync(Client, Bucket, ct);
                _ready = true;
            }
        }
        finally
        {
            _bucketLock.Release();
        }
    }

    /// <summary>Creates the bucket when the storage has none such.</summary>
    internal static async Task EnsureBucketAsync(AmazonS3Client client, string bucket, CancellationToken ct)
    {
        var buckets = await client.ListBucketsAsync(ct);
        if (buckets.Buckets?.Any(b => b.BucketName == bucket) != true)
        {
            await client.PutBucketAsync(bucket, ct);
        }
    }

    private static AmazonS3Client CreateClient(FileStorageOptions options)
    {
        if (string.IsNullOrEmpty(options.ServiceUrl) || string.IsNullOrEmpty(options.AccessKey) || string.IsNullOrEmpty(options.SecretKey))
        {
            throw new InvalidOperationException("File storage is not configured: set Storage:ServiceUrl, Storage:AccessKey and Storage:SecretKey.");
        }

        // RustFS is addressed by path, not by virtual-host bucket names, and checksums are sent only where S3 requires them.
        return new AmazonS3Client(
            new BasicAWSCredentials(options.AccessKey, options.SecretKey),
            new AmazonS3Config
            {
                ServiceURL = options.ServiceUrl,
                ForcePathStyle = true,
                AuthenticationRegion = "us-east-1",
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            });
    }
}

public static class FileStorageRegistration
{
    public static IHostApplicationBuilder AddFileStorage(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<FileStorageOptions>().Bind(builder.Configuration.GetSection(FileStorageOptions.Section));
        builder.Services.TryAddSingleton<IFileStorage, S3FileStorage>();
        return builder;
    }
}
