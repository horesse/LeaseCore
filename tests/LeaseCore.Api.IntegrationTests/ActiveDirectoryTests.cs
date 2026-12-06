using System.Net;
using LeaseCore.Parties.Accounts;

namespace LeaseCore.Api.IntegrationTests;

public sealed class ActiveDirectoryTests(ApiFixture api)
{
    [Fact]
    public async Task Only_access_admins_can_manage_directory_and_the_bind_password_is_never_returned()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        using var staff = await api.CreateClientAsync("minsk1.manager");
        var ct = TestContext.Current.CancellationToken;
        const string path = "/api/access/directory";
        var settings = new SaveDirectorySettings(false, "ldaps://localhost:1", "OU=Staff,DC=test,DC=invalid", "CN=svc,DC=test,DC=invalid", "test-bind-password");

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutJson(path, settings)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostJson($"{path}/test", settings)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsync($"{path}/sync", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await hq.PutJson(path, settings with { Url = "ldap://localhost:1" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await hq.PostJson($"{path}/test", settings)).StatusCode);

        var saved = await hq.PutJson(path, settings).Read<DirectorySettings>();
        Assert.Equal(new DirectorySettings(false, settings.Url, settings.UsersDn, settings.BindDn, true), saved);
        using var read = await hq.GetAsync(path, ct);
        Assert.Equal(saved, await read.Read<DirectorySettings>());
        Assert.DoesNotContain(settings.Password!, await read.Content.ReadAsStringAsync(ct));
        Assert.Equal(saved, await hq.PutJson(path, settings with { Password = null }).Read<DirectorySettings>());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await hq.PutJson(path, settings with { Password = null, Url = "ldaps://localhost:2" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await hq.PostAsync($"{path}/sync", null, ct)).StatusCode);
    }
}
