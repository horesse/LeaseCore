using Amazon.Runtime;
using Amazon.S3;
using System.Collections.Concurrent;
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

/// <summary>
/// Files in RustFS: every tenant in a bucket of its own (<see cref="LeaseCoreTenant.Bucket"/>, docs/multitenancy.md), on
/// the storage of its cluster (<see cref="LeaseCoreTenant.Storage"/>, docs/operations.md, «Места данных»).
/// </summary>
internal sealed class S3FileStorage(IOptions<FileStorageOptions> options, CurrentTenant tenant) : IFileStorage, IDisposable
{
    private readonly SemaphoreSlim _bucketLock = new(1, 1);
    private readonly ConcurrentDictionary<string, AmazonS3Client> _clients = new(StringComparer.Ordinal);
    private readonly HashSet<(string Storage, string Bucket)> _readyBuckets = [];

    private string Bucket => tenant.Required.Bucket;

    private AmazonS3Client Client => _clients.GetOrAdd(tenant.Required.Storage ?? string.Empty, storage => CreateClient(options.Value, storage));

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

    public async Task<long> UsedBytesAsync(CancellationToken ct)
    {
        var request = new ListObjectsV2Request { BucketName = Bucket };
        long total = 0;
        try
        {
            ListObjectsV2Response response;
            do
            {
                response = await Client.ListObjectsV2Async(request, ct);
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
        foreach (var client in _clients.Values)
        {
            client.Dispose();
        }

        _bucketLock.Dispose();
    }

    private async Task EnsureBucketAsync(CancellationToken ct)
    {
        var ready = (tenant.Required.Storage ?? string.Empty, Bucket);
        await _bucketLock.WaitAsync(ct);
        try
        {
            if (!_readyBuckets.Contains(ready))
            {
                await EnsureBucketAsync(Client, ready.Bucket, ct);
                _readyBuckets.Add(ready);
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

    /// <summary>A client of the deployment's storage, or of a cluster's own (<see cref="StorageSite"/>) when <paramref name="storage"/> names one.</summary>
    internal static AmazonS3Client CreateClient(FileStorageOptions options, string? storage)
    {
        if (!string.IsNullOrEmpty(storage))
        {
            var site = StorageSite.Parse(storage);
            options = new FileStorageOptions { ServiceUrl = site.Endpoint.ToString(), AccessKey = site.AccessKey, SecretKey = site.SecretKey };
        }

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

/// <summary>
/// The company's bucket as a place of its data: it goes with the company (docs/platform.md, «Удаление компании») and
/// moves with it to a cluster with its own storage (docs/operations.md, «Места данных»).
/// </summary>
internal sealed class TenantBucket(IOptions<FileStorageOptions> options) : ITenantResource
{
    public Task RegisterAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    // The bucket is created with the company's first file.
    public Task PrepareAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    public async Task<int> CopyDataAsync(LeaseCoreTenant source, LeaseCoreTenant target, bool final, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (Same(source, target))
        {
            return 0;
        }

        using var from = S3FileStorage.CreateClient(options.Value, source.Storage);
        using var to = S3FileStorage.CreateClient(options.Value, target.Storage);
        var have = new Dictionary<string, (long? Size, string? ETag)>(StringComparer.Ordinal);
        await S3FileStorage.EnsureBucketAsync(to, target.Bucket, ct);
        await foreach (var item in ListAsync(to, target.Bucket, ct))
        {
            have[item.Key] = (item.Size, item.ETag);
        }

        var copied = 0;
        var present = new HashSet<string>(StringComparer.Ordinal);
        await foreach (var item in ListAsync(from, source.Bucket, ct))
        {
            present.Add(item.Key);
            if (have.TryGetValue(item.Key, out var there) && there.Size == item.Size && there.ETag == item.ETag)
            {
                continue;
            }

            // A file goes through a temporary file: S3 wants the length of what it is given, a response stream has none to seek.
            using var read = await from.GetObjectAsync(source.Bucket, item.Key, ct);
            await using var buffer = new FileStream(
                Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
            await read.ResponseStream.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            await to.PutObjectAsync(
                new PutObjectRequest { BucketName = target.Bucket, Key = item.Key, InputStream = buffer, ContentType = read.Headers.ContentType, AutoCloseStream = false },
                ct);
            copied++;
        }

        // While the company is read-only nothing changes: what the target has and the source has not was deleted since the first pass.
        if (final)
        {
            foreach (var gone in have.Keys.Where(k => !present.Contains(k)).Chunk(1000))
            {
                await to.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = target.Bucket, Objects = [.. gone.Select(k => new KeyVersion { Key = k })] }, ct);
            }
        }

        return copied;
    }

    public Task CleanUpSiteAsync(LeaseCoreTenant current, LeaseCoreTenant left, CancellationToken ct) =>
        Same(current, left) ? Task.CompletedTask : DeleteAsync(left, ct);

    public async Task DeleteAsync(LeaseCoreTenant tenant, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        using var client = S3FileStorage.CreateClient(options.Value, tenant.Storage);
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

    /// <summary>The same bucket of the same storage.</summary>
    private static bool Same(LeaseCoreTenant a, LeaseCoreTenant b) =>
        string.Equals(a.Storage ?? string.Empty, b.Storage ?? string.Empty, StringComparison.Ordinal) && a.Bucket == b.Bucket;

    private static async IAsyncEnumerable<S3Object> ListAsync(AmazonS3Client client, string bucket, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var list = new ListObjectsV2Request { BucketName = bucket };
        ListObjectsV2Response page;
        do
        {
            try
            {
                page = await client.ListObjectsV2Async(list, ct);
            }
            catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // No file was ever put: nothing to list.
                yield break;
            }

            foreach (var item in page.S3Objects ?? [])
            {
                yield return item;
            }

            list.ContinuationToken = page.NextContinuationToken;
        }
        while (page.IsTruncated == true);
    }
}
