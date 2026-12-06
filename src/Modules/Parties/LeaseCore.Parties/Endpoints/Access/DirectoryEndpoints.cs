using FluentValidation;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Parties.Accounts;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints.Access;

public sealed class SaveDirectorySettingsValidator : AbstractValidator<SaveDirectorySettings>
{
    public SaveDirectorySettingsValidator()
    {
        RuleFor(r => r.Url).NotNull().MaximumLength(512)
            .Must(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "ldaps"
                && uri.HostNameType == UriHostNameType.Dns && uri.UserInfo.Length == 0 && uri.AbsolutePath == "/"
                && uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.Port is -1 or > 0)
            .WithMessage("Укажите адрес LDAPS, например ldaps://dc.company.by:636.");
        RuleFor(r => r.UsersDn).NotEmpty().MaximumLength(1024);
        RuleFor(r => r.BindDn).NotEmpty().MaximumLength(1024);
        RuleFor(r => r.Password).MaximumLength(1024);
    }
}

[Tags("Access")]
public static class DirectoryEndpoints
{
    private const string Entity = "auth.ActiveDirectory";

    [NonTransactional]
    [WolverineGet("/api/access/directory")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static Task<DirectorySettings> Get(IActiveDirectory directory, CancellationToken ct) => directory.ReadAsync(ct);

    [WolverinePut("/api/access/directory")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<DirectorySettings> Save(SaveDirectorySettings request, IActiveDirectory directory, AccountJournal journal, CancellationToken ct)
    {
        var result = await directory.SaveAsync(request, ct);
        await journal.RecordAsync(Entity, "active-directory", [new("Подключение", null, result.Enabled ? "Включено" : "Выключено")], ct);
        return result;
    }

    [WolverinePost("/api/access/directory/test")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<NoContent> Test(SaveDirectorySettings request, IActiveDirectory directory, CancellationToken ct)
    {
        await directory.TestAsync(request, ct);
        return TypedResults.NoContent();
    }

    [WolverinePost("/api/access/directory/sync")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<DirectorySyncResult> Sync(IActiveDirectory directory, AccountJournal journal, CancellationToken ct)
    {
        var result = await directory.SyncAsync(ct);
        await journal.RecordAsync(Entity, "active-directory", [new("Синхронизация", null, $"Добавлено {result.Added}, обновлено {result.Updated}, ошибок {result.Failed}")], ct);
        return result;
    }
}
