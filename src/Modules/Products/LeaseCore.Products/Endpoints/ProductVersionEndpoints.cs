using System.Globalization;
using System.Text.Json;
using LeaseCore.Formulas;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Forms;
using LeaseCore.Products.Formulas;
using LeaseCore.Products.Persistence;
using LeaseCore.Products.Queries;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Products.Endpoints;

/// <param name="Label">Short name the formula editor shows in place of the code (вне ТЗ).</param>
/// <param name="Group">Where the value comes from: the application, its item, the client or the product itself.</param>
/// <param name="Source">The screen and field the value is taken from.</param>
/// <param name="DictionaryCode">For a dictionary characteristic, the dictionary whose entry codes the formula compares.</param>
public sealed record VariableDto(
    string Name, FormulaType Type, string Description, string Label, VariableGroup Group, string Source, string? DictionaryCode);

/// <param name="Tables">FRM-10: reference tables for <c>lookup('code', key)</c> with their row keys.</param>
public sealed record VariableCatalogDto(IReadOnlyList<VariableDto> Variables, IReadOnlyList<string> Functions, IReadOnlyList<LookupTableDto> Tables);

/// <param name="Rows">Coefficient by row key, valid today (вне ТЗ): the editor shows what the table returns.</param>
public sealed record LookupTableDto(string Code, string Name, IReadOnlyList<string> Keys, IReadOnlyDictionary<string, decimal> Rows);

/// <param name="ResultType">Checked when given, e.g. Boolean for a rule condition.</param>
/// <param name="Values">Variable values by name without brackets: numbers, true/false, strings, dates as <c>yyyy-MM-dd</c>.</param>
public sealed record SandboxRequest(string Expression, FormulaType? ResultType, Dictionary<string, JsonElement>? Values);

/// <param name="Errors">FRM-4 problems of the formula itself: syntax, unknown variables or functions, result type.</param>
/// <param name="Inputs">FRM-9: what the value came from.</param>
public sealed record SandboxResult(IReadOnlyList<string> Errors, object? Value, FormulaType? Type, string? Error, IReadOnlyList<FormulaTrace>? Inputs = null);

/// <summary>
/// Endpoints on one product version by id, the id an application keeps (APP-1): the variable catalog (FRM-2),
/// the formula sandbox (FRM-5), the form schema (PRD-5) and the evaluation of terms (FRM-6).
/// </summary>
[Tags("Products")]
public static class ProductVersionEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/product-versions/{versionId:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<ProductVersionDto> Get(long versionId, ProductsDbContext db, CancellationToken ct) =>
        ProductEndpoints.ToDto(await FindAsync(db, versionId, ct), new Dictionary<string, string[]>());

    [NonTransactional]
    [WolverineGet("/api/product-versions/{versionId:long}/variables")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<VariableCatalogDto> Variables(
        long versionId, ProductsDbContext db, ProductReferencesLoader loader, TimeProvider clock, CancellationToken ct)
    {
        var references = await loader.LoadAsync(await FindAsync(db, versionId, ct), ProductEndpoints.Today(clock), ct, allTables: true);
        var variables = ProductVariables.Describe(references.Schemas, references.ExtraFields);
        return new VariableCatalogDto(
            variables.OrderBy(v => v.Name, StringComparer.Ordinal)
                .Select(v => new VariableDto(v.Name, v.Type, v.Description, v.Label, v.Group, v.Source, v.DictionaryCode)).ToList(),
            FormulaEngine.Functions,
            (references.Tables ?? []).OrderBy(t => t.Code, StringComparer.Ordinal)
                .Select(t => new LookupTableDto(t.Code, t.Name, t.Rows.Keys.Order(StringComparer.Ordinal).ToList(), t.Rows)).ToList());
    }

    [WolverinePost("/api/product-versions/{versionId:long}/sandbox")]
    [Authorize(Policy = Policies.ProductOwner)]
    public static async Task<SandboxResult> RunSandbox(
        long versionId, SandboxRequest request, ProductsDbContext db, ProductReferencesLoader loader, TimeProvider clock,
        CancellationToken ct)
    {
        var catalog = await CatalogAsync(await FindAsync(db, versionId, ct), loader, clock, ct);
        return Sandbox(request, catalog);
    }

    [NonTransactional]
    [WolverineGet("/api/product-versions/{versionId:long}/form-schema")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<JsonHttpResult<System.Text.Json.Nodes.JsonObject>> FormSchema(
        long versionId, ProductsDbContext db, ProductReferencesLoader loader, TimeProvider clock, CancellationToken ct)
    {
        var version = await FindAsync(db, versionId, ct);
        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == version.ProductId, ct);
        var references = await loader.LoadAsync(version, ProductEndpoints.Today(clock), ct);
        return TypedResults.Json(FormSchemaBuilder.Build(product, version, references.Schemas, references.ExtraFields));
    }

    [WolverinePost("/api/product-versions/{versionId:long}/evaluate")]
    [Authorize(Policy = Policies.Workspace)]
    public static Task<ProductTermsEvaluation> Evaluate(
        long versionId, ApplicationTerms terms, ProductsDbContext db, ProductReferencesLoader loader, IMessageBus bus,
        CancellationToken ct) =>
        ProductQueryHandler.Handle(new EvaluateProductTerms(versionId, terms), db, loader, bus, ct);

    /// <summary>FRM-5: checks the formula against the catalog, then runs it on the given values.</summary>
    internal static SandboxResult Sandbox(SandboxRequest request, VariableCatalog catalog)
    {
        var check = FormulaEngine.Check(request.Expression, request.ResultType ?? FormulaType.Decimal, catalog);
        var errors = request.ResultType is null
            ? check.Errors.Where(e => !e.StartsWith("Тип результата", StringComparison.Ordinal)).ToList()
            : [.. check.Errors];

        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, element) in request.Values ?? [])
        {
            if (!catalog.TryGet(name, out var variable))
            {
                errors.Add($"Неизвестная переменная [{name}].");
                continue;
            }

            if (!TryRead(element, variable.Type, out var value))
            {
                errors.Add($"[{name}]: ожидается значение типа {variable.Type}.");
                continue;
            }

            values[name] = value;
        }

        if (errors.Count > 0)
        {
            return new SandboxResult(errors, null, null, null);
        }

        var result = request.ResultType is { } type
            ? FormulaEngine.Evaluate(request.Expression, values, type, catalog.Tables)
            : FormulaEngine.Evaluate(request.Expression, values, catalog.Tables);
        return new SandboxResult(
            [], result.Value, result.Value is null ? null : FormulaEngine.TypeOf(result.Value), result.Error, ProductVariables.Trace(result.Inputs));
    }

    private static bool TryRead(JsonElement element, FormulaType type, out object? value)
    {
        value = null;
        if (element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        switch (type)
        {
            case FormulaType.Decimal when element.ValueKind == JsonValueKind.Number:
                value = element.GetDecimal();
                return true;
            case FormulaType.Boolean when element.ValueKind is JsonValueKind.True or JsonValueKind.False:
                value = element.GetBoolean();
                return true;
            case FormulaType.String when element.ValueKind == JsonValueKind.String:
                value = element.GetString();
                return true;
            case FormulaType.Date when element.ValueKind == JsonValueKind.String
                && DateOnly.TryParseExact(element.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date):
                value = date;
                return true;
            default:
                return false;
        }
    }

    private static async Task<VariableCatalog> CatalogAsync(ProductVersion version, ProductReferencesLoader loader, TimeProvider clock, CancellationToken ct)
    {
        var references = await loader.LoadAsync(version, ProductEndpoints.Today(clock), ct, allTables: true);
        return ProductVariables.Build(references.Schemas, references.ExtraFields, references.Tables);
    }

    private static async Task<ProductVersion> FindAsync(ProductsDbContext db, long versionId, CancellationToken ct) =>
        await db.Versions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId, ct)
            ?? throw new NotFoundException($"Версия продукта {versionId} не найдена.");
}
