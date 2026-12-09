using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Origination.Domain;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using Wolverine;

namespace LeaseCore.Origination.Checking;

/// <param name="Errors">APP-4 errors by field path; empty when the application can go to review.</param>
/// <param name="Terms">The product's rate, minimum advance and commission per item (FRM-6), once the terms are complete.</param>
/// <param name="AgentFeePercent">PRD-7: the product's agent fee, percent of the financed amount.</param>
public sealed record ApplicationCheck(IReadOnlyDictionary<string, string[]> Errors, IReadOnlyList<ItemTerms>? Terms, decimal AgentFeePercent = 0,
    ApplicationDocument? ValuedDocument = null)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// APP-4, second level, on real data: asks Products for the form rules, Parties for the parties (with the caller's
/// visibility), Catalog for the characteristics (CHR-4, on the application date) and Products for the eligibility
/// rules (PRD-3), then collects every error by the path of its field.
/// </summary>
public sealed class ApplicationReview(IMessageBus bus, UnitScope scope)
{
    public async Task<ApplicationCheck> CheckAsync(Application application, CancellationToken ct,
        ApplicationDocument? preview = null, IReadOnlyDictionary<int, string[]>? editedCharacteristics = null)
    {
        ArgumentNullException.ThrowIfNull(application);
        var errors = new FieldErrors();
        var source = preview ?? application.Document;
        var document = application.Status == ApplicationStatus.Draft
            ? await PurchaseCurrencies.ResolveAsync(bus, source, application.Date, errors, ct)
            : source;

        var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(application.ProductVersionId), ct);
        ApplicationRules.CheckCompleteness(document, product, errors);

        var viewer = scope.RequireViewer();
        var ids = ApplicationRules.PartyIds(document);
        var parties = ids.Count == 0
            ? []
            : (await bus.InvokeAsync<PartySummaries>(new GetPartySummaries(ids, viewer), ct)).Parties;
        ApplicationRules.CheckParties(document, product, parties, errors);

        var schemas = document.ItemList.Select(i => i.SchemaVersionId).OfType<long>().Distinct().ToList();
        var uniqueFields = document.ItemList.Count > 1 && schemas.Count > 0
            ? (await bus.InvokeAsync<AssetSchemaVersions>(new GetAssetSchemaVersions(schemas), ct)).Schemas
                .Where(s => s.SchemaVersionId.HasValue)
                .ToDictionary(s => s.SchemaVersionId!.Value, s => s.Fields.Where(f => f.Characteristic.IsUnique).ToList())
            : [];
        var seen = new Dictionary<(string Code, string Value), int>();
        for (var i = 0; i < document.ItemList.Count; i++)
        {
            var item = document.ItemList[i];
            if (item.SchemaVersionId is not { } schemaVersionId || errors.Has($"items[{i}].assetTypeId"))
            {
                continue;
            }

            var values = item.Characteristics is null ? new JsonObject() : (JsonObject)item.Characteristics.DeepClone();
            if (editedCharacteristics is null || editedCharacteristics.ContainsKey(i))
            {
                var validation = await bus.InvokeAsync<AssetValuesValidation>(new ValidateAssetValues(schemaVersionId, application.Date, values), ct);
                foreach (var error in validation.Errors)
                {
                    errors.Add($"items[{i}].characteristics.{error.Code}", error.Message);
                }
                if (editedCharacteristics?.GetValueOrDefault(i) is { } edited && validation.Values is { } resolved)
                {
                    foreach (var code in edited.Where(code => values[code] is not null && resolved[code] is null))
                    {
                        errors.Add($"items[{i}].characteristics.{code}", "Поле недоступно при этих значениях других характеристик.");
                    }
                }
            }
            foreach (var field in uniqueFields.GetValueOrDefault(schemaVersionId) ?? [])
            {
                var code = field.Characteristic.Code;
                if (values[code] is not JsonValue value || errors.Has($"items[{i}].characteristics.{code}"))
                {
                    continue;
                }
                var key = (code, value.ToJsonString());
                if (seen.TryGetValue(key, out var first))
                {
                    errors.Add($"items[{i}].characteristics.{code}", $"Значение уже указано у предмета {first + 1}.");
                    if (editedCharacteristics?.ContainsKey(first) == true && !editedCharacteristics.ContainsKey(i))
                    {
                        errors.Add($"items[{first}].characteristics.{code}", $"Значение также указано у предмета {i + 1}.");
                    }
                }
                else
                {
                    seen.Add(key, i);
                }
            }
        }

        IReadOnlyList<ItemTerms>? terms = null;
        var agentFee = 0m;
        var client = parties.FirstOrDefault(p => p.Id == document.Client?.PartyId);
        if (ApplicationRules.ToProductTerms(document, application.Date, client) is { } applicationTerms)
        {
            var evaluation = await bus.InvokeAsync<ProductTermsEvaluation>(new EvaluateProductTerms(application.ProductVersionId, applicationTerms), ct);
            ApplicationRules.AddViolations(evaluation, errors);
            terms = evaluation.Items;
            agentFee = evaluation.AgentFeePercent;
        }

        return new ApplicationCheck(errors.ToDictionary(), terms, agentFee, document);
    }
}
