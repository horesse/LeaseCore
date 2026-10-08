extern alias platform;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LeaseCore.Api.Endpoints;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Parties.Onboarding;
using LeaseCore.Parties.Persistence;
using platform::LeaseCore.Platform.Api.Endpoints;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ExtraKind = platform::LeaseCore.Platform.Api.Domain.ExtraKind;
using PlatformStatus = platform::LeaseCore.Platform.Api.Domain.TenantStatus;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The platform and LeaseCore together (docs/platform.md): a company created in the platform's admin is prepared by the
/// saga (its database, its Keycloak organization, LeaseCore's migrations and reference data, the invitation of its first
/// administrator), and the platform's changes of its status and functions reach LeaseCore through Kafka. Every test
/// creates a company of its own.
/// </summary>
public sealed class PlatformTests(ApiFixture api)
{
    [Fact]
    public async Task A_company_created_in_the_platform_is_prepared_and_its_administrator_completes_the_card()
    {
        using var platform = await api.CreatePlatformClientAsync("tenants.manager");
        var id = NewCode();
        var email = $"{id}.admin@leasecore.local";

        var created = await platform.PostJson("/api/tenants", new CreateTenantRequest(
            id, $"Лизинг {id}", "start", new AdministratorDto(email, "Ковалёв", "Игорь", null, null)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var card = await PreparedAsync(platform, id);
        Assert.Equal(PlatformStatus.Trial, card.Status);
        Assert.Null(card.Provisioning!.Error);
        Assert.NotNull(card.TrialEndsOn);

        // LeaseCore knows the company and its plan without a restart, once the platform's last event arrives.
        using var anonymous = await api.CreateClientAsync(tenantId: id);
        var tenant = await Eventually.Async(() => anonymous.GetJson<TenantInfo>("/api/tenant"), t => t.Status == TenantStatus.Trial);
        Assert.Equal(TenantStatus.Trial, tenant.Status);
        Assert.Equal([Features.Informing], tenant.Features);

        // Keycloak mailed the invitation to set a password; the administrator sets it (here through the admin API).
        Assert.NotEmpty(await LettersToAsync(email));
        await api.ActivateAccountAsync(await PendingSubjectAsync(id));

        using var admin = await api.CreateClientAsync(email, id);
        var onboarding = await admin.GetJson<OnboardingDto>("/api/onboarding");
        Assert.Equal("Ковалёв", onboarding.LastName);
        Assert.Equal("000001", onboarding.PersonnelNumber);
        Assert.Equal("Головной офис", onboarding.UnitName);

        var completed = await admin.PostJson("/api/onboarding", new CompleteOnboardingRequest(
            "Петрович", new DateOnly(1985, 4, 12), "passport", "MP1234567", "Директор"));
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);

        // The administrator is an employee of the head office now and works in the company like any administrator.
        var units = await Eventually.Async(
            async () => await admin.GetAsync("/api/org-units", TestContext.Current.CancellationToken),
            r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, units.StatusCode);
        var list = await units.Read<List<OrgUnitDto>>();
        Assert.Equal(["Головной офис"], list.Select(u => u.Name));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/onboarding", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_platform_changes_the_functions_and_the_status_of_a_working_company()
    {
        using var platform = await api.CreatePlatformClientAsync();
        var id = NewCode();
        (await platform.PostJson("/api/tenants", new CreateTenantRequest(
            id, $"Лизинг {id}", "start", new AdministratorDto($"{id}.admin@leasecore.local", "Сидоренко", "Анна", null, null)))).EnsureSuccessStatusCode();
        await PreparedAsync(platform, id);
        using var anonymous = await api.CreateClientAsync(tenantId: id);
        await Eventually.Async(() => anonymous.GetJson<TenantInfo>("/api/tenant"), t => t.Status == TenantStatus.Trial);

        // W8: the org structure bought on top of «Старт».
        (await platform.PostJson($"/api/tenants/{id}/features", new AddFeatureRequest(Features.OrgStructure, ExtraKind.AddOn, null))).EnsureSuccessStatusCode();
        var bought = await Eventually.Async(() => anonymous.GetJson<TenantInfo>("/api/tenant"), t => t.Features.Contains(Features.OrgStructure));
        Assert.Equal([Features.OrgStructure, Features.Informing], bought.Features);

        // W4: suspended for a reason its staff reads; LeaseCore only reads from then on.
        (await platform.PostJson($"/api/tenants/{id}/status", new ChangeStatusRequest(PlatformStatus.Suspended, "Счёт за октябрь не оплачен"))).EnsureSuccessStatusCode();
        var suspended = await Eventually.Async(() => anonymous.GetJson<TenantInfo>("/api/tenant"), t => t.Status == TenantStatus.Suspended);
        Assert.Equal(TenantStatus.Suspended, suspended.Status);
        Assert.True(suspended.ReadOnly);
        Assert.Equal("Счёт за октябрь не оплачен", suspended.Reason);
    }

    [Fact]
    public async Task A_status_the_lifecycle_does_not_allow_is_refused()
    {
        using var platform = await api.CreatePlatformClientAsync();
        var id = NewCode();
        (await platform.PostJson("/api/tenants", new CreateTenantRequest(
            id, $"Лизинг {id}", "business", new AdministratorDto($"{id}.admin@leasecore.local", "Романов", "Олег", null, null)))).EnsureSuccessStatusCode();
        await PreparedAsync(platform, id);

        var suspended = await platform.PostJson($"/api/tenants/{id}/status", new ChangeStatusRequest(PlatformStatus.Suspended, null));
        var deleted = await platform.PostJson($"/api/tenants/{id}/status", new ChangeStatusRequest(PlatformStatus.Deleted, "Закрыт"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, suspended.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, deleted.StatusCode);
    }

    [Fact]
    public async Task Only_the_administrators_of_the_platform_with_the_role_manage_companies()
    {
        using var finance = await api.CreatePlatformClientAsync("finance.officer");
        using var anonymous = api.Platform.CreateClient();
        var id = NewCode();

        var byFinance = await finance.PostJson("/api/tenants", new CreateTenantRequest(
            id, $"Лизинг {id}", "start", new AdministratorDto($"{id}.admin@leasecore.local", "Иванов", "Иван", null, null)));
        var plans = await finance.GetAsync("/api/plans", TestContext.Current.CancellationToken);
        var byAnonymous = await anonymous.GetAsync("/api/tenants", TestContext.Current.CancellationToken);

        // A token of LeaseCore's realm is not one of the platform's.
        anonymous.DefaultRequestHeaders.Authorization = new("Bearer", await api.GetAccessTokenAsync("hq.admin"));
        var byLeaseCoreAdmin = await anonymous.GetAsync("/api/tenants", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, byFinance.StatusCode);
        Assert.Equal(HttpStatusCode.OK, plans.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, byAnonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, byLeaseCoreAdmin.StatusCode);
    }

    private static string NewCode() => $"t{Guid.NewGuid():N}"[..12];

    /// <summary>The saga runs a fresh database through every module's migrations, so it is given longer than a request.</summary>
    private static async Task<TenantCardDto> PreparedAsync(HttpClient platform, string id)
    {
        var deadline = DateTime.UtcNow.AddMinutes(2);
        while (true)
        {
            var card = await platform.GetJson<TenantCardDto>($"/api/tenants/{id}");
            if (card.Status != PlatformStatus.Provisioning || card.Provisioning?.Error is not null || DateTime.UtcNow > deadline)
            {
                Assert.True(card.Provisioning?.Error is null, $"The preparation failed: {card.Provisioning?.Error}");
                Assert.NotEqual(PlatformStatus.Provisioning, card.Status);
                return card;
            }

            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
    }

    private async Task<string> PendingSubjectAsync(string id)
    {
        using var tenant = api.InTenant(id);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PartiesDbContext>();
        return (await db.PendingAdministrators.SingleAsync(TestContext.Current.CancellationToken)).AccountSubject;
    }

    private async Task<List<JsonNode>> LettersToAsync(string email)
    {
        using var http = new HttpClient { BaseAddress = api.MailpitAddress };
        var found = await Eventually.Async(
            async () => JsonNode.Parse(await http.GetStringAsync($"api/v1/search?query=to:{Uri.EscapeDataString(email)}", TestContext.Current.CancellationToken))!,
            r => r["messages"]!.AsArray().Count > 0);
        return [.. found["messages"]!.AsArray().Select(m => m!)];
    }
}
