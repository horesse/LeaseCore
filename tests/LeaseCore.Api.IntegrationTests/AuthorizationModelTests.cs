using System.Text;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Builders;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// ORG-17: the authorization model (deploy/openfga) checked by OpenFGA's own CLI, the way a developer runs it: the tests
/// of the model pass, and the JSON the API writes to the store is the DSL transformed. On a difference the JSON is
/// rewritten and the test fails, so a local run updates the file and CI rejects a model whose JSON was not committed.
/// </summary>
public sealed class AuthorizationModelTests
{
    private const string Cli = "openfga/cli:v0.8.1";

    [Fact]
    public async Task Model_tests_pass()
    {
        var (exit, output) = await RunCliAsync("model", "test", "--tests", "/model/leasecore.fga.yaml");

        Assert.True(exit == 0, output.Stdout + output.Stderr);
        Assert.Matches(@"Tests (\d+)/\1 passing", output.Stdout + output.Stderr);
    }

    [Fact]
    public async Task Committed_json_is_the_dsl_transformed()
    {
        var (exit, output) = await RunCliAsync("model", "transform", "--file", "/model/leasecore.fga");
        Assert.True(exit == 0, output.Stderr);

        var actual = JsonNode.Parse(output.Stdout)!;
        var path = Path.Combine(Folder(), "leasecore.json");
        if (JsonNode.DeepEquals(JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)), actual))
        {
            return;
        }

        await File.WriteAllTextAsync(path, actual.ToJsonString(new() { WriteIndented = true }) + "\n", TestContext.Current.CancellationToken);
        Assert.Fail($"The authorization model changed and its JSON was written to {path}: commit it with the .fga file.");
    }

    private static async Task<(long Exit, (string Stdout, string Stderr) Output)> RunCliAsync(params string[] args)
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = new ContainerBuilder(Cli).WithCommand(args).WithWorkingDirectory("/model");
        foreach (var file in Directory.GetFiles(Folder()))
        {
            if (Path.GetExtension(file) == ".fga")
            {
                // The CLI includes carriage returns from a Windows checkout in condition expressions.
                var dsl = (await File.ReadAllTextAsync(file, ct)).ReplaceLineEndings("\n");
                builder = builder.WithResourceMapping(Encoding.UTF8.GetBytes(dsl), FilePath.Of($"/model/{Path.GetFileName(file)}"));
            }
            else
            {
                builder = builder.WithResourceMapping(FilePath.Of(file), DirectoryPath.Of("/model/"));
            }
        }

        await using var cli = builder.Build();
        await cli.StartAsync(ct);
        var exit = await cli.GetExitCodeAsync(ct);
        return (exit, await cli.GetLogsAsync(timestampsEnabled: false, ct: ct));
    }

    private static string Folder() => Path.Combine(ApiFixture.RepositoryRoot(), "deploy", "openfga");
}
