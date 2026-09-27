using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Search.Index;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Wolverine;

namespace LeaseCore.Search.Endpoints;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <summary>A row of the contract register. <see cref="Overdue"/> is the account's (SRC-1); a partner never gets it (E7). <see cref="Compliance"/> is a status code, so a partial mask would still read it: it is hidden whole.</summary>
public sealed record ContractHit(
    long Id,
    string Number,
    DateOnly SignedOn,
    string Status,
    [property: Sensitive(MaskMode.Full)] string Compliance,
    long ProductId,
    string ProductName,
    long ClientId,
    string ClientName,
    long ApplicationId,
    string ApplicationNumber,
    string Currency,
    decimal Cost,
    decimal Financed,
    int TermMonths,
    string? ManagerName,
    IReadOnlyList<string> AssetTypes,
    long OwnerUnitId,
    decimal? Overdue,
    DateOnly? OverdueSince)
{
    public static ContractHit From(IndexedContract hit, bool partner)
    {
        var d = hit.Contract;
        return new(
            d.Id, d.Number, d.SignedOn, d.Status, d.Compliance, d.ProductId, d.ProductName, d.ClientId, d.ClientName, d.ApplicationId,
            d.ApplicationNumber, d.Currency, d.Cost, d.Financed, d.TermMonths, d.ManagerName, d.AssetTypes, d.OwnerUnitId,
            partner ? null : hit.Overdue, partner ? null : hit.OverdueSince);
    }
}

/// <summary>SRC-2: a characteristic the register filters by, with the operators its type allows.</summary>
public sealed record SearchableCharacteristic(
    string Code, string Name, CharacteristicKind Type, string? DictionaryCode, string? Unit, IReadOnlyList<FilterOperator> Operators);

/// <summary>SRC-1 contract register, SRC-2 characteristic filters, SRC-3 full-text search. Every query is filtered by ORG-6.</summary>
internal static class SearchEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/search").WithTags("Search");

        group.MapPost("/contracts", async (ContractSearchRequest request, ContractIndex index, UnitScope scope, IMessageBus bus, CancellationToken ct) =>
            {
                // E7: a partner sees no payments, so neither the overdue amount nor an order or a filter by it.
                if (scope.IsPartner && (request.Overdue == true || string.Equals(request.Sort, "overdue", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new ForbiddenException("Просрочка по договорам партнёру недоступна.");
                }

                var kinds = (await SearchableAsync(bus, ct)).ToDictionary(c => c.Code, c => c.Type, StringComparer.Ordinal);
                var query = ContractQuery.Build(request, scope.RequireViewer(), kinds);
                var (items, total) = await index.SearchAsync(query, ct);
                var size = query["size"]!.GetValue<int>();
                return new PagedResult<ContractHit>(items.Select(i => ContractHit.From(i, scope.IsPartner)).ToList(), total, Math.Max(request.Page, 1), size);
            })
            .RequireAuthorization(Policies.Workspace);

        // SRC-4: the register with the same filters and order, as xlsx; the pages are read one after another.
        group.MapPost("/contracts/export", async (
                ContractSearchRequest request, ContractIndex index, UnitScope scope, IMessageBus bus, HttpContext http, TimeProvider clock, CancellationToken ct) =>
            {
                if (scope.IsPartner && (request.Overdue == true || string.Equals(request.Sort, "overdue", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new ForbiddenException("Просрочка по договорам партнёру недоступна.");
                }

                var kinds = (await SearchableAsync(bus, ct)).ToDictionary(c => c.Code, c => c.Type, StringComparer.Ordinal);
                var viewer = scope.RequireViewer();
                var rows = new List<ContractHit>();
                for (var page = 1; rows.Count < XlsxExport<ContractHit>.MaxRows; page++)
                {
                    var query = ContractQuery.Build(request with { Page = page, PageSize = ContractQuery.MaxPageSize }, viewer, kinds);
                    var (items, total) = await index.SearchAsync(query, ct);
                    rows.AddRange(items.Select(i => ContractHit.From(i, scope.IsPartner)));
                    if (items.Count < ContractQuery.MaxPageSize || rows.Count >= total)
                    {
                        break;
                    }
                }

                var export = scope.IsPartner ? PartnerExport : StaffExport;
                return export.File(http, "Договоры", rows, DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
            })
            .RequireAuthorization(Policies.Workspace);

        // SRC-3: the Ctrl+K search over contracts.
        group.MapGet("/", async (string? q, ContractIndex index, UnitScope scope, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(q))
                {
                    return (IReadOnlyList<ContractHit>)[];
                }

                var query = ContractQuery.Build(new ContractSearchRequest(Q: q, PageSize: 8), scope.RequireViewer(), new Dictionary<string, CharacteristicKind>());
                var (items, _) = await index.SearchAsync(query, ct);
                return items.Select(i => ContractHit.From(i, scope.IsPartner)).ToList();
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapGet("/characteristics", async (IMessageBus bus, CancellationToken ct) => await SearchableAsync(bus, ct))
            .RequireAuthorization(Policies.Workspace);
    }

    private static readonly Dictionary<string, string> StatusLabels = new(StringComparer.Ordinal)
    {
        ["Signed"] = "Подписан",
        ["Active"] = "Действует",
        ["Completed"] = "Завершён",
        ["Terminated"] = "Расторгнут",
        ["BoughtOut"] = "Выкуплен",
    };

    private static readonly Dictionary<string, string> ComplianceLabels = new(StringComparer.Ordinal)
    {
        ["NotChecked"] = "не проверен",
        ["Approved"] = "одобрен",
        ["ManualReview"] = "на ручной проверке",
        ["Rejected"] = "отклонён",
    };

    /// <summary>SRC-4: the register's columns; E7: a partner's file has no overdue columns at all.</summary>
    private static readonly XlsxExport<ContractHit> PartnerExport = Columns(new XlsxExport<ContractHit>());

    private static readonly XlsxExport<ContractHit> StaffExport = Columns(new XlsxExport<ContractHit>())
        .Column("Просрочка", c => c.Overdue, XlsxFormat.Money, 14)
        .Column("Просрочка с", c => c.OverdueSince, XlsxFormat.Date, 12);

    private static XlsxExport<ContractHit> Columns(XlsxExport<ContractHit> export) => export
        .Column("Номер", c => c.Number, width: 22)
        .Column("Дата", c => c.SignedOn, XlsxFormat.Date, 12)
        .Column("Статус", c => c.Status, s => StatusLabels.GetValueOrDefault(s, s), width: 12)
        .Column("Комплаенс", c => c.Compliance, s => ComplianceLabels.GetValueOrDefault(s, s), width: 18)
        .Column("Продукт", c => c.ProductName, width: 28)
        .Column("Клиент", c => c.ClientName, width: 36)
        .Column("Заявление", c => c.ApplicationNumber, width: 18)
        .Column("Предметы", c => c.AssetTypes, t => string.Join(", ", t), width: 28)
        .Column("Валюта", c => c.Currency, width: 8)
        .Column("Стоимость", c => c.Cost, XlsxFormat.Money, 16)
        .Column("Финансирование", c => c.Financed, XlsxFormat.Money, 16)
        .Column("Срок, мес.", c => c.TermMonths, XlsxFormat.Integer, 10)
        .Column("Менеджер", c => c.ManagerName, width: 24);

    /// <summary>ORG-9: sensitive characteristics are not indexed, so they are not offered as filters either.</summary>
    private static async Task<IReadOnlyList<SearchableCharacteristic>> SearchableAsync(IMessageBus bus, CancellationToken ct)
    {
        var all = await bus.InvokeAsync<CharacteristicsInfo>(new GetAllCharacteristics(), ct);
        return all.Characteristics
            .Where(c => !c.IsSensitive)
            .Select(c => new SearchableCharacteristic(c.Code, c.Name, c.Type, c.DictionaryCode, c.Unit, Operators(c.Type)))
            .ToList();
    }

    private static IReadOnlyList<FilterOperator> Operators(CharacteristicKind kind) => kind switch
    {
        CharacteristicKind.String => [FilterOperator.Equals, FilterOperator.Contains, FilterOperator.In],
        CharacteristicKind.Integer or CharacteristicKind.Decimal or CharacteristicKind.Money => [FilterOperator.Equals, FilterOperator.Range, FilterOperator.In],
        CharacteristicKind.Date => [FilterOperator.Equals, FilterOperator.Range],
        CharacteristicKind.Boolean => [FilterOperator.Equals],
        _ => [FilterOperator.Equals, FilterOperator.In],
    };
}
