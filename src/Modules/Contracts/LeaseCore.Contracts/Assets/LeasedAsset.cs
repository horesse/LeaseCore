using System.Text.Json;
using System.Text.Json.Nodes;
using JasperFx;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Infrastructure.Files;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Contracts.Assets;

public enum AssetOperation
{
    Inspection = 1, Policy, Claim, SupplierInvoice, SupplierPaid, Delivered, Handover,
    Registration, Deregistration, RecoveryStarted, RecoveryVisit, Recovered, Storage, Valuation, Sale, SupplyOrder, RecoveryExpense,
}

public enum AssetStatus { AwaitingDelivery = 1, ReadyForHandover, OnLease, Recovery, Stored, Sold, BoughtOut, Closed }

public enum InsurancePayer { Lessee = 1, Lessor }

public sealed record AssetOperationRequest(
    AssetOperation Operation, DateOnly On, string? Reference, string? Party, string? Location,
    string? Note, decimal? Amount, DateOnly? Until, int? Mileage, string? Condition, string? Currency,
    InsurancePayer? InsurancePayer = null, string? InsurerCode = null, string? PolicyTypeCode = null,
    string? RegistrationAuthorityCode = null, JsonObject? PolicyValues = null);

public enum InspectionReason { Handover = 1, Scheduled, Return }

public sealed record InspectionChecklist(
    InspectionReason Reason, bool? ExteriorIntact, bool? InteriorIntact, bool? SerialMatches, bool? UsedAsIntended);

public enum InspectionPhotoView { Front = 1, Rear, Interior, Odometer, Overall }

public sealed record InspectionPhoto(Guid Id, InspectionPhotoView View, FileKind Kind);

public sealed record AssetOperationRecorded(
    AssetOperationRequest Details, Actor By, DateTimeOffset At,
    InspectionChecklist? Checklist = null, IReadOnlyList<InspectionPhoto>? Photos = null,
    int? ReplacesPolicyEntry = null, string? VoidReason = null);

/// <summary>Operational history for one item position on a contract. The signed specifications stay in its revisions.</summary>
public sealed class LeasedAsset
{
    [Identity]
    public string StreamKey { get; set; } = null!;

    public List<AssetOperationRecorded> Operations { get; set; } = [];

    public static string Key(long contractId, int index) => FormattableString.Invariant($"asset/{contractId}/{index}");

    public void Apply(AssetOperationRecorded operation) => Operations.Add(operation);

    public AssetStatus Status(Contract contract)
    {
        if (Has(AssetOperation.Sale)) return AssetStatus.Sold;
        if (Has(AssetOperation.Recovered)) return AssetStatus.Stored;
        if (Has(AssetOperation.RecoveryStarted)) return AssetStatus.Recovery;
        if (contract.Status == ContractStatus.BoughtOut) return AssetStatus.BoughtOut;
        if (contract.IsClosed) return AssetStatus.Closed;
        if (contract.ActivatedOn is not null || Has(AssetOperation.Handover)) return AssetStatus.OnLease;
        return Has(AssetOperation.Delivered) ? AssetStatus.ReadyForHandover : AssetStatus.AwaitingDelivery;
    }

    public IReadOnlyList<AssetOperation> Available(Contract contract, AssetOperationsConfiguration configuration)
    {
        var status = Status(contract);
        var registered = Operations.LastOrDefault(x => x.Details.Operation is AssetOperation.Registration or AssetOperation.Deregistration)
            ?.Details.Operation == AssetOperation.Registration;
        if (status is AssetStatus.Sold or AssetStatus.BoughtOut)
            return registered ? [AssetOperation.Deregistration] : [];
        var operations = new List<AssetOperation>();
        if (configuration.Inspection != AssetInspectionMode.None) operations.Add(AssetOperation.Inspection);
        if (configuration.Insurance) operations.Add(AssetOperation.Policy);
        if (configuration.Insurance || Policies().Any()) operations.Add(AssetOperation.Claim);
        if (registered) operations.Add(AssetOperation.Deregistration);
        else if (configuration.Registration) operations.Add(AssetOperation.Registration);
        if (!contract.IsClosed)
        {
            if (!Has(AssetOperation.SupplyOrder) && !Has(AssetOperation.SupplierInvoice) && status == AssetStatus.AwaitingDelivery)
                operations.Add(AssetOperation.SupplyOrder);
            if (!Has(AssetOperation.SupplierInvoice)) operations.Add(AssetOperation.SupplierInvoice);
            if (Last(AssetOperation.SupplierInvoice)?.Details.Amount > SupplierPaid()) operations.Add(AssetOperation.SupplierPaid);
            if (!Has(AssetOperation.Delivered) && status != AssetStatus.OnLease) operations.Add(AssetOperation.Delivered);
            if (status == AssetStatus.ReadyForHandover) operations.Add(AssetOperation.Handover);
        }
        if (contract.Status == ContractStatus.Terminated && status == AssetStatus.Closed) operations.Add(AssetOperation.RecoveryStarted);
        if (status == AssetStatus.Recovery) operations.AddRange([AssetOperation.RecoveryVisit, AssetOperation.Recovered]);
        if (status is AssetStatus.Recovery or AssetStatus.Stored) operations.Add(AssetOperation.RecoveryExpense);
        if (status == AssetStatus.Stored)
        {
            operations.AddRange([AssetOperation.Storage, AssetOperation.Valuation]);
            if (Has(AssetOperation.Valuation)) operations.Add(AssetOperation.Sale);
        }
        return operations;
    }

    public AssetOperationRecorded Record(Contract contract, AssetOperationsConfiguration configuration, AssetOperationRequest request,
        Actor actor, DateTimeOffset now, DateOnly today, int? replacesPolicyEntry = null)
    {
        if (replacesPolicyEntry is { } entry)
        {
            CurrentPolicy(entry);
            if (request.Operation != AssetOperation.Policy) throw new DomainException("Для исправления выберите полис.");
        }
        else if (!Available(contract, configuration).Contains(request.Operation))
        {
            throw new ConflictException("Действие недоступно в текущем состоянии предмета.");
        }
        var clean = request with
        {
            Reference = Clean(request.Reference, 150), Party = Clean(request.Party, 300),
            Location = Clean(request.Location, 350), Note = Clean(request.Note, 1500),
            Condition = Clean(request.Condition, 500), Currency = Clean(request.Currency, 3)?.ToUpperInvariant(),
            PolicyValues = request.Operation == AssetOperation.Policy ? request.PolicyValues : null,
            InsurerCode = request.Operation == AssetOperation.Policy ? request.InsurerCode : null,
            PolicyTypeCode = request.Operation == AssetOperation.Policy ? request.PolicyTypeCode : null,
            InsurancePayer = request.Operation == AssetOperation.Policy ? request.InsurancePayer : null,
            RegistrationAuthorityCode = request.Operation == AssetOperation.Registration ? request.RegistrationAuthorityCode : null,
        };
        if (clean.On < contract.SignedOn || clean.On > today && clean.Operation != AssetOperation.Policy || clean.Until < clean.On || clean.Mileage < 0
            || clean.Amount is { } amount && (amount <= 0 || amount >= 10_000_000_000_000_000m || amount != decimal.Round(amount, 2))
            || clean.Currency is { } currency && (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)))
        {
            throw new DomainException("Проверьте даты, пробег, сумму и валюту операции.");
        }
        var complete = clean.Operation switch
        {
            AssetOperation.Inspection => clean.Condition is not null && clean.Location is not null,
            AssetOperation.Policy => clean.Party is not null && clean.Reference is not null && clean.Until is not null
                && clean.Condition is not null && clean.InsurancePayer is { } payer && Enum.IsDefined(payer)
                && (clean.Amount is null || clean.Currency is not null),
            AssetOperation.Claim => clean.Note is not null,
            AssetOperation.SupplyOrder => clean.Party is not null && clean.Reference is not null && clean.Amount is not null && clean.Currency is not null,
            AssetOperation.SupplierInvoice => clean.Party is not null && clean.Reference is not null && clean.Amount is not null && clean.Currency is not null
                && (!Has(AssetOperation.SupplyOrder) || clean.On >= Last(AssetOperation.SupplyOrder)?.Details.On),
            AssetOperation.SupplierPaid => Last(AssetOperation.SupplierInvoice)?.Details is { } invoice && clean.Reference is not null
                && clean.On >= invoice.On && clean.Currency == invoice.Currency && clean.Amount is not null
                && clean.Amount <= invoice.Amount - SupplierPaid() && !Operations.Any(x => x.Details.Operation == AssetOperation.SupplierPaid
                    && string.Equals(x.Details.Reference, clean.Reference, StringComparison.OrdinalIgnoreCase)),
            AssetOperation.Delivered or AssetOperation.Storage => clean.Location is not null,
            AssetOperation.Handover => clean.Reference is not null && clean.On >= Last(AssetOperation.Delivered)?.Details.On,
            AssetOperation.Registration => clean.Party is not null && clean.Reference is not null
                && (configuration.TechnicalInspection || clean.Until is null)
                && (Last(AssetOperation.Deregistration) is not { } deregistration || clean.On >= deregistration.Details.On),
            AssetOperation.Deregistration => clean.Reference is not null && clean.On >= Last(AssetOperation.Registration)?.Details.On,
            AssetOperation.RecoveryStarted => clean.Note is not null && clean.On >= contract.ClosedOn,
            AssetOperation.RecoveryVisit => clean.Note is not null && clean.On >= Last(AssetOperation.RecoveryStarted)?.Details.On,
            AssetOperation.Recovered => clean.Reference is not null && clean.Location is not null && clean.On >= Last(AssetOperation.RecoveryStarted)?.Details.On,
            AssetOperation.RecoveryExpense => clean.Reference is not null && clean.Note is not null && clean.Amount is not null && clean.Currency is not null
                && clean.On >= Last(AssetOperation.RecoveryStarted)?.Details.On,
            AssetOperation.Valuation => clean.Party is not null && clean.Amount is not null && clean.Currency is not null && clean.On >= Last(AssetOperation.Recovered)?.Details.On,
            AssetOperation.Sale => Last(AssetOperation.Valuation)?.Details is { } valuation && clean.Party is not null
                && clean.Reference is not null && clean.Amount is not null && clean.Currency == valuation.Currency && clean.On >= valuation.On,
            _ => false,
        };
        if (!complete) throw new DomainException("Заполните обязательные поля и проверьте последовательность дат.");
        if (clean.Operation == AssetOperation.Policy)
        {
            ValidatePolicyFields(configuration.PolicyFields, clean.PolicyValues);
            if (Policies().Any(p => p.Entry != replacesPolicyEntry && p.Event.Details.InsurerCode == clean.InsurerCode
                && string.Equals(p.Event.Details.Reference, clean.Reference, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictException("Полис с таким номером уже записан для этого страховщика.");
        }
        if (clean.Operation == AssetOperation.Sale && clean.Amount < Last(AssetOperation.Valuation)?.Details.Amount * 0.9m && clean.Note is null)
            throw new DomainException("При цене ниже 90% оценки укажите в комментарии протокол согласования продажи.");
        return new(clean, actor, now, ReplacesPolicyEntry: replacesPolicyEntry);
    }

    public IEnumerable<(int Entry, AssetOperationRecorded Event)> Policies()
    {
        var replaced = Operations.Select(o => o.ReplacesPolicyEntry).OfType<int>().ToHashSet();
        return Operations.Select((operation, entry) => (Entry: entry, Event: operation))
            .Where(p => p.Event.Details.Operation == AssetOperation.Policy && p.Event.VoidReason is null && !replaced.Contains(p.Entry));
    }

    public AssetOperationRecorded CurrentPolicy(int entry) => Policies().FirstOrDefault(p => p.Entry == entry).Event
        ?? throw new ConflictException("Полис уже изменён или аннулирован. Обновите карточку предмета.");

    public AssetOperationRecorded VoidPolicy(int entry, string? reason, Actor actor, DateTimeOffset now) =>
        new(CurrentPolicy(entry).Details, actor, now, ReplacesPolicyEntry: entry,
            VoidReason: Clean(reason, 1500) ?? throw new DomainException("Укажите причину аннулирования."));

    private static void ValidatePolicyFields(IReadOnlyList<PolicyField> fields, JsonObject? values)
    {
        if ((values ?? []).Any(pair => fields.All(f => f.Code != pair.Key)))
            throw new DomainException("В полисе указаны поля, которых нет в настройках вида имущества.");
        foreach (var field in fields)
        {
            var value = values?[field.Code] as JsonValue;
            var valid = field.Kind switch
            {
                PolicyFieldKind.Text => value is not null && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) && text.Length <= 500,
                PolicyFieldKind.Number => value is not null && value.TryGetValue<decimal>(out _),
                PolicyFieldKind.Date => value is not null && value.TryGetValue<string>(out var date)
                    && DateOnly.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out _),
                PolicyFieldKind.Boolean => value?.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
                _ => false,
            };
            if (!valid && (field.Required || values?[field.Code] is not null))
                throw new DomainException($"Проверьте поле полиса «{field.Name}».");
        }
    }

    public AssetOperationRecorded? Last(AssetOperation operation) => Operations.LastOrDefault(x => x.Details.Operation == operation);

    public decimal SupplierPaid() => Operations.Where(x => x.Details.Operation == AssetOperation.SupplierPaid).Sum(x => x.Details.Amount ?? 0);

    private bool Has(AssetOperation operation) => Last(operation) is not null;

    private static string? Clean(string? value, int max)
    {
        var trimmed = value?.Trim();
        if (trimmed?.Length > max) throw new DomainException($"Длина поля не должна превышать {max} символов.");
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
