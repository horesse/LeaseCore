using System.Net;
using System.Text.RegularExpressions;
using LeaseCore.Infrastructure.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Search.Index;

/// <summary>
/// The company's contract indexes as a place of its data (docs/platform.md, «Удаление компании»): every version of the
/// mapping (<c>neman-contracts-v1</c>, <c>neman-contracts-v2</c>) goes with the company. The index itself is created by
/// <see cref="ContractIndexRebuild"/> and on the first write. A move to a cluster with an Elasticsearch of its own
/// (docs/operations.md, «Места данных») builds the index there again from the database: it is a projection.
/// </summary>
internal sealed partial class ContractIndexTenants(ElasticsearchClient elasticsearch, IServiceScopeFactory scopes, CurrentTenant tenants) : ITenantResource
{
    public Task RegisterAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    public Task PrepareAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// The final pass, with the company read-only, indexes every contract in the target's Elasticsearch, read from the
    /// frozen source: its rows are the target's. The first pass has nothing to do, the contracts still change.
    /// </summary>
    public async Task<int> CopyDataAsync(LeaseCoreTenant source, LeaseCoreTenant target, bool final, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (!final || Same(source, target) || !elasticsearch.At(target.Search).IsConfigured)
        {
            return 0;
        }

        var there = new LeaseCoreTenant
        {
            Id = source.Id,
            Identifier = source.Identifier,
            Name = source.Name,
            ConnectionString = source.ConnectionString,
            Bucket = source.Bucket,
            Storage = source.Storage,
            Search = target.Search,
            Demo = source.Demo,
        };
        using (tenants.Use(there))
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ContractIndex>().RebuildAsync(ct);
        }

        return 0;
    }

    public Task CleanUpSiteAsync(LeaseCoreTenant current, LeaseCoreTenant left, CancellationToken ct) =>
        Same(current, left) ? Task.CompletedTask : DeleteAsync(left, ct);

    public async Task DeleteAsync(LeaseCoreTenant tenant, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var elastic = elasticsearch.At(tenant.Search);
        if (!elastic.IsConfigured)
        {
            return;
        }

        // Elasticsearch deletes indexes by name only (action.destructive_requires_name): the company's are listed first,
        // and a company whose code starts like this one's (neman, neman-west) keeps its own.
        var listed = await elastic.SendAsync(HttpMethod.Get, $"_cat/indices/{tenant.Id}-*?format=json&h=index", null, ct);
        foreach (var index in listed?.AsArray().Select(i => i?["index"]?.GetValue<string>()) ?? [])
        {
            if (index is not null && Version().Match(index) is { Success: true } match && match.Groups["tenant"].Value == tenant.Id)
            {
                try
                {
                    await elastic.SendAsync(HttpMethod.Delete, index, null, ct);
                }
                catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
                {
                    // A repeated deletion removed it already.
                }
            }
        }
    }

    /// <summary>The same Elasticsearch.</summary>
    private static bool Same(LeaseCoreTenant a, LeaseCoreTenant b) => string.Equals(a.Search ?? string.Empty, b.Search ?? string.Empty, StringComparison.Ordinal);

    [GeneratedRegex(@"^(?<tenant>.+)-contracts-v\d+$")]
    private static partial Regex Version();
}
