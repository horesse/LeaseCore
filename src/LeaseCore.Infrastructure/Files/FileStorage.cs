using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Platform.Contracts;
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

    /// <summary>The bytes of every file of the current company: the quota «Хранилище файлов».</summary>
    Task<long> UsedBytesAsync(CancellationToken ct);
}

/// <summary>Files in RustFS: every tenant in a bucket of its own (<see cref="LeaseCoreTenant.Bucket"/>, docs/multitenancy.md).</summary>
internal sealed class S3FileStorage(IOptions<FileStorageOptions> options, CurrentTenant tenant) : IFileStorage, IDisposable
{
    private readonly SemaphoreSlim _bucketLock = new(1, 1);
    private readonly Lazy<AmazonS3Client> _client = new(() => CreateClient(options.Value));
    private readonly HashSet<string> _readyBuckets = new(StringComparer.Ordinal);

    private string Bucket => tenant.Required.Bucket;

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        await _client.Value.PutObjectAsync(
            new PutObjectRequest { BucketName = Bucket, Key = key, InputStream = content, ContentType = contentType, AutoCloseStream = false },
            ct);
    }

    public async Task<Stream> OpenAsync(string key, CancellationToken ct)
    {
        var response = await _client.Value.GetObjectAsync(Bucket, key, ct);
        return response.ResponseStream;
    }

    public async Task DeleteAsync(string key, CancellationToken ct) =>
        await _client.Value.DeleteObjectAsync(Bucket, key, ct);

    public async Task<long> UsedBytesAsync(CancellationToken ct)
    {
        var request = new ListObjectsV2Request { BucketName = Bucket };
        long total = 0;
        try
        {
            ListObjectsV2Response response;
            do
            {
                response = await _client.Value.ListObjectsV2Async(request, ct);
                total += response.S3Objects?.Sum(o => o.Size ?? 0) ?? 0;
                request.ContinuationToken = response.NextContinuationToken;
            }
            while (response.IsTruncated == true);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // No file was ever put: the bucket is created with the first one.
        }

        return total;
    }

    public void Dispose()
    {
        if (_client.IsValueCreated)
        {
            _client.Value.Dispose();
        }

        _bucketLock.Dispose();
    }

    private async Task EnsureBucketAsync(CancellationToken ct)
    {
        var bucket = Bucket;
        await _bucketLock.WaitAsync(ct);
        try
        {
            if (!_readyBuckets.Contains(bucket))
            {
                var buckets = await _client.Value.ListBucketsAsync(ct);
                if (buckets.Buckets?.Any(b => b.BucketName == bucket) != true)
                {
                    await _client.Value.PutBucketAsync(bucket, ct);
                }

                _readyBuckets.Add(bucket);
            }
        }
        finally
        {
            _bucketLock.Release();
        }
    }

    internal static AmazonS3Client CreateClient(FileStorageOptions options)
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
        builder.Services.AddUsageMeter<StorageMeter>();
        builder.Services.AddSingleton<ITenantResource, TenantBucket>();
        return builder;
    }
}

/// <summary>The quota «Хранилище файлов»: the bytes in the company's bucket.</summary>
internal sealed class StorageMeter(IFileStorage storage) : IUsageMeter
{
    public string Resource => QuotaResources.Storage;

    public Task<long> MeasureAsync(UsageMonth month, CancellationToken ct) => storage.UsedBytesAsync(ct);
}

/// <summary>The company's bucket as a place of its data: it goes with the company (docs/platform.md, «Удаление компании»).</summary>
internal sealed class TenantBucket(IOptions<FileStorageOptions> options) : ITenantResource
{
    public Task RegisterAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    // The bucket is created with the company's first file.
    public Task PrepareAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    public async Task DeleteAsync(LeaseCoreTenant tenant, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        using var client = S3FileStorage.CreateClient(options.Value);
        try
        {
            var list = new ListObjectsV2Request { BucketName = tenant.Bucket };
            ListObjectsV2Response page;
            do
            {
                page = await client.ListObjectsV2Async(list, ct);
                if (page.S3Objects is { Count: > 0 } objects)
                {
                    await client.DeleteObjectsAsync(
                        new DeleteObjectsRequest { BucketName = tenant.Bucket, Objects = [.. objects.Select(o => new KeyVersion { Key = o.Key })] }, ct);
                }

                list.ContinuationToken = page.NextContinuationToken;
            }
            while (page.IsTruncated == true);

            await client.DeleteBucketAsync(tenant.Bucket, ct);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // No file was ever put, or a repeated deletion removed the bucket already.
        }
    }
}
