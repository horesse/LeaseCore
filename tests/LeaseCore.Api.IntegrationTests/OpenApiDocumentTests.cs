using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Checks the committed OpenAPI document used to generate the web client.</summary>
public sealed class OpenApiDocumentTests(ApiFixture api)
{
    /// <summary>The authority the committed document names: the AppHost's Keycloak, not this run's container.</summary>
    private const string DevAuthority = "http://localhost:8080/realms/leasecore";

    [Fact]
    public Task Committed_document_matches_the_api() =>
        MatchesAsync(api.Factory.Services, "web", api.Authority, DevAuthority);

    private static async Task MatchesAsync(IServiceProvider services, string client, string authority, string devAuthority)
    {
        var provider = services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);

        // orval names a function and a hook after each operation id.
        var ids = document.Paths.Values.SelectMany(p => p.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>()).Select(o => o.OperationId).ToList();
        Assert.All(ids, id => Assert.False(string.IsNullOrEmpty(id)));
        Assert.Empty(ids.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key));

        await using var text = new StringWriter();
        document.SerializeAsV31(new OpenApiJsonWriter(text));
        var actual = text.ToString().Replace(authority.TrimEnd('/'), devAuthority, StringComparison.Ordinal).ReplaceLineEndings("\n") + "\n";

        var path = Path.Combine(ApiFixture.RepositoryRoot(), "src", "clients", client, "openapi.json");
        var committed = File.Exists(path) ? (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n") : "";
        if (committed == actual)
        {
            return;
        }

        await File.WriteAllTextAsync(path, actual, TestContext.Current.CancellationToken);
        Assert.Fail($"The OpenAPI document changed and was written to {path}. Rebuild the SPA (npm run build regenerates the client), fix what no longer compiles and commit the file.");
    }
}
