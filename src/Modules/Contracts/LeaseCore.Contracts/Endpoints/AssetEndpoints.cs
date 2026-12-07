using System.Text.Json;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Assets;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Wolverine;
using Wolverine.Http;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Endpoints;

public sealed record LeasedAssetRow(
    long ContractId, int Index, string ContractNumber, string ClientName, string AssetType, string? Identifier,
    string? Supplier, decimal Cost, string Currency, AssetStatus Status, string? Location, DateOnly? LastInspectionOn,
    DateOnly? InsuredThrough, DateOnly? DeliveryDue, DateOnly? DeliveredOn, DateOnly? SupplierPaidOn, string? RegistrationNumber,
    string OwnerUnitPath, DateOnly? NextInspectionOn, decimal RemainingPrincipal, string? Insurer,
    string? PolicyType, InsurancePayer? PolicyPayer, string? SupplyReference, decimal? SupplyAmount, string? SupplyCurrency, decimal SupplyPaid,
    string PurchaseCurrency, bool InsuranceApplies, bool InsuranceRequired, bool RegistrationApplies, string? ValuationCurrency,
    DateOnly? TechnicalInspectionUntil);

public sealed record AssetHistoryRow(
    AssetOperationRequest Details, DateTimeOffset RecordedAt, string? RecordedBy,
    InspectionChecklist? Checklist, IReadOnlyList<InspectionPhoto> Photos,
    int Entry, bool CanChangePolicy, int? ReplacesPolicyEntry, string? VoidReason);

public sealed record VoidAssetPolicyRequest(string Reason);

public sealed record RecordInspectionRequest(
    DateOnly On, string Location, int? Mileage, string? Note, InspectionChecklist Checklist);

public sealed record LeasedAssetView(
    LeasedAssetRow Asset, IReadOnlyList<CharacteristicValue> Characteristics, IReadOnlyList<AssetHistoryRow> History,
    IReadOnlyList<AssetOperation> Actions, AssetOperationsConfiguration Configuration);

public sealed record AssetCurrencyTotal(string Currency, decimal Amount);

public sealed record LeasedAssetPage(
    IReadOnlyList<LeasedAssetRow> Items, int Page, int Total, int PageSize, int OnLease, int WithoutPolicy, int InspectionOverdue,
    IReadOnlyList<AssetCurrencyTotal> Residuals, IReadOnlyList<string> AssetTypes, IReadOnlyList<string> Units);

public enum AssetSection { Register, Supplies, Insurance, Registration, Recovery }

public enum CoverageFilter { Active, Expired, Missing }

public sealed class AssetFilter
{
    [FromQuery] public string? Q { get; set; }
    [FromQuery] public AssetSection? Section { get; set; }
    [FromQuery] public AssetStatus? Status { get; set; }
    [FromQuery] public CoverageFilter? Coverage { get; set; }
    [FromQuery] public string? AssetType { get; set; }
    [FromQuery] public string? Unit { get; set; }
    [FromQuery] public string? Supplier { get; set; }
    [FromQuery] public bool? OpenSupplies { get; set; }
    [FromQuery] public string? Insurer { get; set; }
    [FromQuery] public InsurancePayer? PolicyPayer { get; set; }
}

[Tags("LeasingAssets")]
[MartenStore(typeof(IContractsStore))]
public static class AssetEndpoints
{
    private static readonly XlsxExport<LeasedAssetRow> Exporter = new XlsxExport<LeasedAssetRow>()
        .Column("Предмет", r => r.AssetType, width: 32)
        .Column("Идентификатор предмета", r => r.Identifier, width: 25)
        .Column("Договор", r => r.ContractNumber, width: 25)
        .Column("Клиент", r => r.ClientName, width: 36)
        .Column("Поставщик", r => r.Supplier, width: 36)
        .Column("Стоимость покупки", r => r.Cost, XlsxFormat.Money)
        .Column("Валюта покупки", r => r.PurchaseCurrency, width: 16)
        .Column("Остаток по графику", r => r.RemainingPrincipal, XlsxFormat.Money, 22)
        .Column("Валюта графика", r => r.Currency, width: 16)
        .Column("Местонахождение", r => r.Location, width: 36)
        .Column("Последний осмотр", r => r.LastInspectionOn, XlsxFormat.Date)
        .Column("Полис до", r => r.InsuredThrough, XlsxFormat.Date)
        .Column("Страховщик", r => r.Insurer, width: 30)
        .Column("На учёте под номером", r => r.RegistrationNumber, width: 25)
        .Column("Техосмотр до", r => r.TechnicalInspectionUntil, XlsxFormat.Date);

    [WolverineGet("/api/leasing-assets")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<LeasedAssetPage> List(
        [AsParameters] AssetFilter filter, IQuerySession session, UnitScope scope, TimeProvider clock, HttpContext http, int? page, CancellationToken ct)
    {
        const int pageSize = 25;
        var today = Today(clock);
        var rows = await ToRowsAsync(session, scope, http, today, ct).ToListAsync(ct);
        var filtered = rows.Where(r => Matches(r, filter, today)).ToList();
        var current = Math.Clamp(page ?? 1, 1, Math.Max(1, (filtered.Count + pageSize - 1) / pageSize));
        var active = rows.Where(r => r.Status == AssetStatus.OnLease).ToList();
        var residuals = active.GroupBy(r => r.Currency).OrderBy(g => g.Key)
            .Select(g => new AssetCurrencyTotal(g.Key, g.Sum(r => r.RemainingPrincipal))).ToList();
        return new(filtered.Skip((current - 1) * pageSize).Take(pageSize).ToList(), current, filtered.Count, pageSize,
            active.Count, active.Count(r => r.InsuranceRequired && (r.InsuredThrough is null || r.InsuredThrough < today)),
            active.Count(r => r.NextInspectionOn < today), residuals, rows.Select(r => r.AssetType).Distinct().Order().ToList(),
            rows.Select(r => r.OwnerUnitPath).Distinct().Order().ToList());
    }

    [WolverineGet("/api/leasing-assets/export")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<IResult> Export(
        [AsParameters] AssetFilter filter, IQuerySession session, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var today = Today(clock);
        var rows = await ToRowsAsync(session, scope, http, today, ct).Where(r => Matches(r, filter, today))
            .Take(XlsxExport<LeasedAssetRow>.MaxRows).ToListAsync(ct);
        return Exporter.File(http, "Предметы лизинга", rows, today);
    }

    private static async IAsyncEnumerable<LeasedAssetRow> ToRowsAsync(
        IQuerySession session, UnitScope scope, HttpContext http, DateOnly today, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        const int batchSize = 200;
        var contracts = session.Query<Contract>().VisibleTo(scope);
        var before = long.MaxValue;
        while (true)
        {
            var results = await contracts.Where(c => c.Id < before).OrderByDescending(c => c.Id).Take(batchSize).ToListAsync(ct);
            if (results.Count == 0) yield break;
            before = results[^1].Id;
            var revisionIds = results.ToDictionary(c => c.Id, c => RevisionTimeline.Current(c.Revisions, today).Id);
            var revisions = (await session.LoadManyAsync<Revision>(ct, revisionIds.Values)).ToDictionary(r => r.Id);
            var keys = results.SelectMany(c => revisions[revisionIds[c.Id]].Snapshot.Items.Select(i => LeasedAsset.Key(c.Id, i.Index))).ToArray();
            var operations = (await session.LoadManyAsync<LeasedAsset>(ct, keys)).ToDictionary(a => a.StreamKey);
            foreach (var contract in results)
            {
                var revision = revisions[revisionIds[contract.Id]];
                var sensitive = SensitiveDataMasking.CanReadSensitive(http, contract.OwnerUnitPath);
                foreach (var item in revision.Snapshot.Items)
                {
                    var asset = operations.GetValueOrDefault(LeasedAsset.Key(contract.Id, item.Index)) ?? new LeasedAsset();
                    yield return Row(contract, revision, item, asset, sensitive, today);
                }
            }
            if (results.Count < batchSize) yield break;
        }
    }

    private static bool Matches(LeasedAssetRow row, AssetFilter filter, DateOnly today)
    {
        bool Includes(string? value, string term) => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
        if (filter.Status is { } status && row.Status != status
            || filter.AssetType is { Length: > 0 } type && row.AssetType != type
            || filter.Unit is { Length: > 0 } unit && row.OwnerUnitPath != unit
            || filter.Supplier is { Length: > 0 } supplier && !Includes(row.Supplier, supplier)
            || filter.Insurer is { Length: > 0 } insurer && !Includes(row.Insurer, insurer)
            || filter.PolicyPayer is { } payer && row.PolicyPayer != payer
            || filter.Q?.Trim() is { Length: > 0 } q
                && !Includes(row.ContractNumber, q) && !Includes(row.ClientName, q) && !Includes(row.AssetType, q) && !Includes(row.Identifier, q))
        {
            return false;
        }
        var covered = row.InsuredThrough is null ? CoverageFilter.Missing : row.InsuredThrough < today ? CoverageFilter.Expired : CoverageFilter.Active;
        if (filter.Coverage is { } coverage && (!row.InsuranceApplies || covered != coverage)) return false;
        return filter.Section switch
        {
            AssetSection.Supplies => filter.OpenSupplies == true
                ? row.Status is AssetStatus.AwaitingDelivery or AssetStatus.ReadyForHandover
                : row.Supplier is not null || row.Status is AssetStatus.AwaitingDelivery or AssetStatus.ReadyForHandover,
            AssetSection.Insurance => row.InsuranceApplies,
            AssetSection.Registration => row.RegistrationApplies,
            AssetSection.Recovery => row.Status is AssetStatus.Recovery or AssetStatus.Stored or AssetStatus.Sold or AssetStatus.Closed,
            _ => true,
        };
    }

    [WolverineGet("/api/leasing-assets/{contractId:long}/{index:int}")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<LeasedAssetView> Get(
        long contractId, int index, IQuerySession session, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var today = Today(clock);
        var (contract, revision, item) = await FindAsync(contractId, index, session, scope, today, ct);
        var asset = await session.LoadAsync<LeasedAsset>(LeasedAsset.Key(contractId, index), ct) ?? new LeasedAsset();
        return View(contract, revision, item, asset, http, today);
    }

    [WolverinePost("/api/leasing-assets/{contractId:long}/{index:int}/operations")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static async Task<LeasedAssetView> Record(
        long contractId, int index, AssetOperationRequest request, IDocumentSession session, UnitScope scope, TimeProvider clock,
        HttpContext http, IMessageBus bus, CancellationToken ct)
    {
        if (request.Operation == AssetOperation.Inspection)
            throw new DomainException("Запишите осмотр с чек-листом и фотографиями.");
        var today = Today(clock);
        var (contract, revision, item) = await FindAsync(contractId, index, session, scope, today, ct);
        scope.EnsureWritable(contract.OwnerUnitPath);
        var key = LeasedAsset.Key(contractId, index);
        var stream = await session.Events.FetchForWriting<LeasedAsset>(key, ct);
        var asset = stream.Aggregate ?? new LeasedAsset();
        var configuration = Configuration(item);
        if (!asset.Available(contract, configuration).Contains(request.Operation))
            throw new ConflictException("Действие недоступно в текущем состоянии предмета.");
        var details = await ResolveReferencesAsync(request, null, bus, ct);
        var operation = asset.Record(contract, configuration, details, ContractEndpoints.Author(http.User), clock.GetUtcNow(), today);
        Append(session, key, stream, operation);
        var recorded = new LeasedAsset { StreamKey = key, Operations = [.. asset.Operations, operation] };
        return View(contract, revision, item, recorded, http, today);
    }

    [WolverinePut("/api/leasing-assets/{contractId:long}/{index:int}/policies/{entry:int}")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static Task<LeasedAssetView> UpdatePolicy(
        long contractId, int index, int entry, AssetOperationRequest request, IDocumentSession session, UnitScope scope,
        TimeProvider clock, HttpContext http, IMessageBus bus, CancellationToken ct) =>
        ChangePolicyAsync(contractId, index, entry, request, null, session, scope, clock, http, bus, ct);

    [WolverinePost("/api/leasing-assets/{contractId:long}/{index:int}/policies/{entry:int}/void")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static Task<LeasedAssetView> VoidPolicy(
        long contractId, int index, int entry, VoidAssetPolicyRequest request, IDocumentSession session, UnitScope scope,
        TimeProvider clock, HttpContext http, IMessageBus bus, CancellationToken ct) =>
        ChangePolicyAsync(contractId, index, entry, null, request.Reason, session, scope, clock, http, bus, ct);

    private static async Task<LeasedAssetView> ChangePolicyAsync(
        long contractId, int index, int entry, AssetOperationRequest? request, string? reason,
        IDocumentSession session, UnitScope scope, TimeProvider clock, HttpContext http, IMessageBus bus, CancellationToken ct)
    {
        var today = Today(clock);
        var (contract, revision, item) = await FindAsync(contractId, index, session, scope, today, ct);
        scope.EnsureWritable(contract.OwnerUnitPath);
        var key = LeasedAsset.Key(contractId, index);
        var stream = await session.Events.FetchForWriting<LeasedAsset>(key, ct);
        var asset = stream.Aggregate ?? new LeasedAsset();
        var previous = asset.CurrentPolicy(entry).Details;
        var author = ContractEndpoints.Author(http.User);
        var operation = request is null
            ? asset.VoidPolicy(entry, reason, author, clock.GetUtcNow())
            : asset.Record(contract, Configuration(item), await ResolveReferencesAsync(
                request with { Operation = AssetOperation.Policy }, previous, bus, ct), author, clock.GetUtcNow(), today, entry);
        Append(session, key, stream, operation);
        return View(contract, revision, item, new LeasedAsset { StreamKey = key, Operations = [.. asset.Operations, operation] }, http, today);
    }

    private static async Task<AssetOperationRequest> ResolveReferencesAsync(
        AssetOperationRequest request, AssetOperationRequest? previous, IMessageBus bus, CancellationToken ct)
    {
        async Task<string> NameAsync(string dictionary, string? code, string message)
        {
            if (string.IsNullOrEmpty(code)) throw new DomainException(message);
            var lookup = await bus.InvokeAsync<ActiveDictionaryEntries>(new GetActiveDictionaryEntries(dictionary, request.On), ct);
            return lookup.Entries.FirstOrDefault(e => e.Code == code)?.Name ?? throw new DomainException(message);
        }

        if (request.Operation == AssetOperation.Policy)
        {
            var insurer = previous?.On == request.On && previous.InsurerCode == request.InsurerCode && request.InsurerCode is not null
                ? previous.Party! : await NameAsync("insurers", request.InsurerCode, "Выберите страховщика из справочника на дату начала полиса.");
            var type = previous?.On == request.On && previous.PolicyTypeCode == request.PolicyTypeCode && request.PolicyTypeCode is not null
                ? previous.Condition! : await NameAsync("insurance-types", request.PolicyTypeCode, "Выберите вид страхования из справочника на дату начала полиса.");
            request = request with { Party = insurer, Condition = type, Currency = request.Amount is null ? null : request.Currency };
        }
        if (request.Operation == AssetOperation.Registration)
            request = request with { Party = await NameAsync("registration-authorities", request.RegistrationAuthorityCode, "Выберите орган регистрации из справочника на дату операции.") };
        if (request.Amount.HasValue && request.Operation is not (AssetOperation.SupplierPaid or AssetOperation.Sale)
            && (previous?.Currency != request.Currency || previous?.On != request.On))
            await NameAsync("currencies", request.Currency, "Выберите валюту суммы из справочника на дату операции.");
        return request;
    }

    [WolverinePost("/api/leasing-assets/{contractId:long}/{index:int}/inspections")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static async Task<LeasedAssetView> RecordInspection(
        long contractId, int index, IDocumentSession session, UnitScope scope, TimeProvider clock, IFileStorage storage,
        IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json, HttpContext http, CancellationToken ct)
    {
        var today = Today(clock);
        var (contract, revision, item) = await FindAsync(contractId, index, session, scope, today, ct);
        scope.EnsureWritable(contract.OwnerUnitPath);
        var configuration = Configuration(item);
        if (configuration.Inspection == AssetInspectionMode.None)
            throw new ConflictException("Осмотры для этого вида имущества отключены.");
        if (!http.Request.HasFormContentType) throw new DomainException("Осмотр отправляется вместе с фотографиями.");
        var form = await http.Request.ReadFormAsync(ct);
        RecordInspectionRequest request;
        try
        {
            request = JsonSerializer.Deserialize<RecordInspectionRequest>(form["inspection"].ToString(), json.Value.SerializerOptions)
                ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new DomainException("Проверьте поля осмотра.");
        }
        var checklist = request.Checklist;
        var vehicle = configuration.Inspection == AssetInspectionMode.Vehicle;
        InspectionPhotoView[] views = vehicle
            ? [InspectionPhotoView.Front, InspectionPhotoView.Rear, InspectionPhotoView.Interior, InspectionPhotoView.Odometer]
            : form.Files.Count > 0 ? [InspectionPhotoView.Overall] : [];
        if (checklist is null || !Enum.IsDefined(checklist.Reason) || checklist.ExteriorIntact is null || checklist.UsedAsIntended is null
            || form.Files.Count != views.Length || vehicle && (checklist.InteriorIntact is null || checklist.SerialMatches is null)
            || !vehicle && (request.Mileage is not null || checklist.InteriorIntact is not null || checklist.SerialMatches is not null))
        {
            throw new DomainException(vehicle ? "Заполните чек-лист осмотра и приложите четыре фотографии." : "Проверьте поля и фото общего осмотра.");
        }
        var files = new List<(InspectionPhoto Photo, IFormFile File)>();
        foreach (var view in views)
        {
            var file = form.Files.GetFile(view.ToString());
            if (file is null || file.Length is <= 0 or > 5 * 1024 * 1024)
                throw new DomainException($"Проверьте фотографию «{view}». Максимальный размер 5 МБ.");
            await using var content = file.OpenReadStream();
            var kind = FileKinds.Detect(content);
            if (kind is not (FileKind.Jpeg or FileKind.Png))
                throw new DomainException("Фотографии принимаются в JPEG или PNG.");
            files.Add((new(Guid.NewGuid(), view, kind.Value), file));
        }

        var key = LeasedAsset.Key(contractId, index);
        var stream = await session.Events.FetchForWriting<LeasedAsset>(key, ct);
        var asset = stream.Aggregate ?? new LeasedAsset();
        var details = new AssetOperationRequest(AssetOperation.Inspection, request.On, null, null, request.Location,
            request.Note, null, null, request.Mileage, "Чек-лист осмотра", null);
        var operation = asset.Record(contract, configuration, details, ContractEndpoints.Author(http.User), clock.GetUtcNow(), today) with
        {
            Checklist = checklist,
            Photos = files.Select(f => f.Photo).ToList(),
        };
        var recorded = new LeasedAsset { StreamKey = key, Operations = [.. asset.Operations, operation] };
        var uploaded = new List<string>();
        try
        {
            foreach (var (photo, file) in files)
            {
                var name = PhotoKey(contractId, index, photo.Id);
                await using var content = file.OpenReadStream();
                await storage.PutAsync(name, content, FileKinds.ContentType(photo.Kind), ct);
                uploaded.Add(name);
            }
            Append(session, key, stream, operation);
            await session.SaveChangesAsync(ct);
        }
        catch
        {
            foreach (var name in uploaded) await storage.DeleteAsync(name, CancellationToken.None);
            throw;
        }
        return View(contract, revision, item, recorded, http, today);
    }

    [WolverineGet("/api/leasing-assets/{contractId:long}/{index:int}/photos/{photoId:guid}")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<IResult> DownloadPhoto(
        long contractId, int index, Guid photoId, IQuerySession session, UnitScope scope, TimeProvider clock, IFileStorage storage,
        HttpContext http, CancellationToken ct)
    {
        var (contract, _, _) = await FindAsync(contractId, index, session, scope, Today(clock), ct);
        if (!SensitiveDataMasking.CanReadSensitive(http, contract.OwnerUnitPath))
            return TypedResults.NotFound();
        var asset = await session.LoadAsync<LeasedAsset>(LeasedAsset.Key(contractId, index), ct);
        var photo = asset?.Operations.SelectMany(o => o.Photos ?? []).FirstOrDefault(p => p.Id == photoId);
        if (photo is null) return TypedResults.NotFound();
        var content = await storage.OpenAsync(PhotoKey(contractId, index, photo.Id), ct);
        SecurityLog.ProtectedResponse(http, "download", "asset-inspection-photo", contractId);
        var extension = photo.Kind == FileKind.Png ? "png" : "jpg";
        return TypedResults.Stream(content, FileKinds.ContentType(photo.Kind), $"inspection-{photo.View}.{extension}");
    }

    private static string PhotoKey(long contractId, int index, Guid photoId) =>
        FormattableString.Invariant($"assets/{contractId}/{index}/{photoId:N}");

    private static void Append(IDocumentSession session, string key, JasperFx.Events.IEventStream<LeasedAsset> stream, AssetOperationRecorded operation)
    {
        if (stream.Aggregate is null)
        {
            session.Events.StartStream<LeasedAsset>(key, operation);
        }
        else
        {
            stream.AppendOne(operation);
        }
    }

    private static async Task<(Contract Contract, Revision Revision, ItemSnapshot Item)> FindAsync(
        long contractId, int index, IQuerySession session, UnitScope scope, DateOnly today, CancellationToken ct)
    {
        var contract = await ContractEndpoints.LoadVisibleAsync(session, scope, contractId, ct);
        var revision = contract is null ? null : await session.LoadAsync<Revision>(RevisionTimeline.Current(contract.Revisions, today).Id, ct);
        var item = revision?.Snapshot.Items.SingleOrDefault(i => i.Index == index);
        if (contract is null || item is null || revision is null) throw new NotFoundException("Предмет лизинга не найден или недоступен.");
        return (contract, revision, item);
    }

    private static LeasedAssetView View(Contract contract, Revision revision, ItemSnapshot item, LeasedAsset asset, HttpContext http, DateOnly today)
    {
        var sensitive = SensitiveDataMasking.CanReadSensitive(http, contract.OwnerUnitPath);
        var mayRevise = RecordActions.May(http, Policies.ContractRevise, contract.OwnerUnitPath);
        var configuration = Configuration(item);
        var editablePolicies = mayRevise ? asset.Policies().Select(p => p.Entry).ToHashSet() : [];
        return new(Row(contract, revision, item, asset, sensitive, today),
            item.Characteristics.Where(c => sensitive || !c.Sensitive).ToList(),
            asset.Operations.Select((e, entry) => new AssetHistoryRow(e.Details, e.At, e.By.Name, e.Checklist,
                sensitive ? e.Photos ?? [] : [], entry, editablePolicies.Contains(entry), e.ReplacesPolicyEntry, e.VoidReason)).Reverse().ToList(),
            mayRevise ? asset.Available(contract, configuration) : [], configuration);
    }

    private static AssetOperationsConfiguration Configuration(ItemSnapshot item) =>
        item.Operations ?? AssetOperationsConfiguration.Legacy(item.Characteristics.Select(c => c.Code));

    private static LeasedAssetRow Row(Contract contract, Revision revision, ItemSnapshot item, LeasedAsset asset, bool sensitive, DateOnly today)
    {
        var configuration = Configuration(item);
        var identifier = item.Characteristics.FirstOrDefault(c => (sensitive || !c.Sensitive)
            && c.Code.Equals(configuration.IdentifierCharacteristic, StringComparison.OrdinalIgnoreCase))?.Value?.ToString();
        var invoice = asset.Last(AssetOperation.SupplierInvoice)?.Details;
        var supply = asset.Last(AssetOperation.SupplyOrder)?.Details;
        var policies = asset.Policies().Select(p => p.Event.Details).ToList();
        var policy = policies.Where(p => p.On <= today).MaxBy(p => p.Until);
        var registration = asset.Operations.LastOrDefault(x => x.Details.Operation is AssetOperation.Registration or AssetOperation.Deregistration)?.Details;
        var registered = registration?.Operation == AssetOperation.Registration;
        var inspection = asset.Operations.Where(x => x.Details.Operation == AssetOperation.Inspection).MaxBy(x => x.Details.On)?.Details.On;
        var scheduled = revision.Schedule.Lines.Where(l => l.Date <= today).LastOrDefault()?.Balance ?? revision.Schedule.Financed;
        var remaining = revision.Schedule.Cost > 0 ? Math.Round(scheduled * item.Cost / revision.Schedule.Cost, 2, MidpointRounding.AwayFromZero) : 0;
        return new(contract.Id, item.Index, contract.Number, contract.ClientName, item.AssetTypeName, identifier,
            invoice?.Party ?? supply?.Party ?? revision.Snapshot.Suppliers.FirstOrDefault(s => s.Party.Id == item.SupplierId)?.Party.DisplayName,
            item.OriginalPrice, contract.Currency, asset.Status(contract),
            asset.Operations.LastOrDefault(x => x.Details.Operation != AssetOperation.Policy && x.Details.Location is not null)?.Details.Location,
            inspection, policy?.Until, invoice?.Until ?? supply?.Until, asset.Last(AssetOperation.Delivered)?.Details.On, asset.Last(AssetOperation.SupplierPaid)?.Details.On,
            registered ? registration!.Reference : null, contract.OwnerUnitPath,
            configuration.Inspection != AssetInspectionMode.None && configuration.InspectionIntervalMonths is { } interval
                ? (inspection ?? contract.ActivatedOn ?? asset.Last(AssetOperation.Handover)?.Details.On)?.AddMonths(interval) : null,
            remaining, policy?.Party,
            policy?.Condition, policy?.InsurancePayer, supply?.Reference ?? invoice?.Reference, invoice?.Amount ?? supply?.Amount,
            invoice?.Currency ?? supply?.Currency, asset.SupplierPaid(), item.PurchaseCurrency ?? contract.Currency,
            configuration.Insurance || policies.Count > 0, configuration.InsuranceRequired,
            configuration.Registration || registered, asset.Last(AssetOperation.Valuation)?.Details.Currency,
            registered ? registration!.Until : null);
    }

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().Date);
}
