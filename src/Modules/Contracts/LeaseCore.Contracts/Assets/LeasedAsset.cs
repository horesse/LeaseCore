using JasperFx;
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
    InsurancePayer? InsurancePayer = null);

public enum InspectionReason { Handover = 1, Scheduled, Return }

public sealed record InspectionChecklist(
    InspectionReason Reason, bool? ExteriorIntact, bool? InteriorIntact, bool? SerialMatches, bool? UsedAsIntended);

public enum InspectionPhotoView { Front = 1, Rear, Interior, Odometer }

public sealed record InspectionPhoto(Guid Id, InspectionPhotoView View, FileKind Kind);

public sealed record AssetOperationRecorded(
    AssetOperationRequest Details, Actor By, DateTimeOffset At,
    InspectionChecklist? Checklist = null, IReadOnlyList<InspectionPhoto>? Photos = null);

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

    public IReadOnlyList<AssetOperation> Available(Contract contract)
    {
        var status = Status(contract);
        var registered = Operations.LastOrDefault(x => x.Details.Operation is AssetOperation.Registration or AssetOperation.Deregistration)
            ?.Details.Operation == AssetOperation.Registration;
        if (status is AssetStatus.Sold or AssetStatus.BoughtOut)
            return registered ? [AssetOperation.Deregistration] : [];
        var operations = new List<AssetOperation> { AssetOperation.Inspection, AssetOperation.Policy, AssetOperation.Claim };
        operations.Add(registered ? AssetOperation.Deregistration : AssetOperation.Registration);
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

    public AssetOperationRecorded Record(Contract contract, AssetOperationRequest request, Actor actor, DateTimeOffset now, DateOnly today)
    {
        if (!Available(contract).Contains(request.Operation))
        {
            throw new ConflictException("Действие недоступно в текущем состоянии предмета.");
        }
        var clean = request with
        {
            Reference = Clean(request.Reference, 150), Party = Clean(request.Party, 300),
            Location = Clean(request.Location, 350), Note = Clean(request.Note, 1500),
            Condition = Clean(request.Condition, 500), Currency = Clean(request.Currency, 3)?.ToUpperInvariant(),
        };
        if (clean.On < contract.SignedOn || clean.On > today || clean.Until < clean.On || clean.Mileage < 0
            || clean.Amount is { } amount && (amount <= 0 || amount >= 10_000_000_000_000_000m || amount != decimal.Round(amount, 2))
            || clean.Currency is { } currency && (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)))
        {
            throw new DomainException("Проверьте даты, пробег, сумму и валюту операции.");
        }
        var complete = clean.Operation switch
        {
            AssetOperation.Inspection => clean.Condition is not null && clean.Location is not null,
            AssetOperation.Policy => clean.Party is not null && clean.Reference is not null && clean.Until is not null
                && clean.Condition is not null && clean.InsurancePayer is { } payer && Enum.IsDefined(payer),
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
            AssetOperation.Registration => clean.Party is "ГАИ" or "Гостехнадзор" && clean.Reference is not null,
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
        if (clean.Operation == AssetOperation.Sale && clean.Amount < Last(AssetOperation.Valuation)?.Details.Amount * 0.9m && clean.Note is null)
            throw new DomainException("При цене ниже 90% оценки укажите в комментарии протокол согласования продажи.");
        return new(clean, actor, now);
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
