using System.Net;
using System.Text.RegularExpressions;
using LeaseCore.Infrastructure.Tenancy;

namespace LeaseCore.Search.Index;

/// <summary>
/// The company's contract indexes as a place of its data (docs/platform.md, «Удаление компании»): every version of the
/// mapping (<c>neman-contracts-v1</c>, <c>neman-contracts-v2</c>) goes with the company. The index itself is created by
/// <see cref="ContractIndexRebuild"/> and on the first write.
/// </summary>
internal sealed partial class ContractIndexTenants(ElasticsearchClient elastic) : ITenantResource
{
    public Task RegisterAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    public Task PrepareAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    public async Task DeleteAsync(LeaseCoreTenant tenant, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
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

    [GeneratedRegex(@"^(?<tenant>.+)-contracts-v\d+$")]
    private static partial Regex Version();
}
