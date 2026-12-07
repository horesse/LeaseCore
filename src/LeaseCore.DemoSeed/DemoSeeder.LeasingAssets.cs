using System.Text;
using System.Text.Json;
using LeaseCore.Contracts.Assets;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;

namespace LeaseCore.DemoSeed;

public sealed partial class DemoSeeder
{
    private sealed partial class OperationsSeed
    {
        private async Task SeedCarOperationsAsync(ContractDto active, ContractDto pending, string supplier, CancellationToken ct)
        {
            const string branch = "Минск, демонстрационная площадка «Север»";
            var activeId = active.Snapshot.Items.Single().Index;
            var pendingId = pending.Snapshot.Items.Single().Index;
            var first = await SeedSupplyAsync(active, activeId, "ДЕМО-П-01", supplier, 40_000, 40_000, ct);
            first = await StepAsync(first, Operation(AssetOperation.Delivered, active.SignedOn, "ДЕМО-НАК-01", location: branch), ct);
            first = await StepAsync(first, Operation(AssetOperation.Handover, active.SignedOn, "ДЕМО-АКТ-01", location: branch), ct);
            if (active.Actions.Contains(ContractAction.Activate))
            {
                await PostAsync<ContractDto>(manager, $"/api/contracts/{active.Id}/activate",
                    new ContractActionRequest(active.SignedOn, "Демо. Подписан акт передачи"), ct);
            }

            first = await StepAsync(first, Operation(AssetOperation.Registration, active.SignedOn, "ДЕМО-ГАИ-01", party: "ГАИ",
                until: active.SignedOn.AddMonths(11)) with { RegistrationAuthorityCode = "gai" }, ct);
            first = await StepAsync(first, Operation(AssetOperation.Policy, active.SignedOn, "ДЕМО-КАСКО-01",
                party: "ООО «Демо Страхование»", amount: 750, currency: "EUR", until: active.SignedOn.AddYears(1),
                condition: "КАСКО", payer: InsurancePayer.Lessee) with { InsurerCode = "demo", PolicyTypeCode = "casco" }, ct);
            first = await StepAsync(first, Operation(AssetOperation.Claim, active.SignedOn, "ДЕМО-СТР-01",
                note: "Скол на лобовом стекле. Акт осмотра приложен. Событие учебное."), ct);
            if (first.Actions.Contains(AssetOperation.Inspection) && !first.History.Any(h => h.Details.Operation == AssetOperation.Inspection))
            {
                await SeedInspectionAsync(first.Asset, active.SignedOn, branch, ct);
            }

            await SeedSupplyAsync(pending, pendingId, "ДЕМО-П-02", supplier, 36_500, 12_000, ct);
        }

        private async Task<LeasedAssetView> SeedSupplyAsync(
            ContractDto contract, int index, string reference, string supplier, decimal amount, decimal paid, CancellationToken ct)
        {
            var asset = await GetAsync<LeasedAssetView>(manager, AssetUrl(contract.Id, index), ct);
            var date = contract.SignedOn;
            var due = date.AddDays(10);
            asset = await StepAsync(asset, Operation(AssetOperation.SupplyOrder, date, reference, party: supplier, amount: amount,
                currency: "EUR", until: due), ct);
            var invoice = $"{reference}-СЧЁТ";
            asset = await StepAsync(asset, Operation(AssetOperation.SupplierInvoice, date, invoice, party: supplier, amount: amount,
                currency: "EUR", until: due), ct);
            if (asset.Asset.SupplyPaid == 0 && asset.History.Any(h => h.Details.Operation == AssetOperation.SupplierInvoice && h.Details.Reference == invoice))
            {
                asset = await StepAsync(asset, Operation(AssetOperation.SupplierPaid, date, $"{reference}-ПП", amount: paid, currency: "EUR"), ct);
            }

            return asset;
        }

        private async Task SeedReturnOperationsAsync(ContractDto contract, CancellationToken ct)
        {
            if (contract.Actions.Contains(ContractAction.Terminate))
            {
                contract = await PostAsync<ContractDto>(admin, $"/api/contracts/{contract.Id}/terminate",
                    new ContractActionRequest(contract.SignedOn, "Демо. Прекращение договора по соглашению сторон"), ct);
            }
            if (contract.Status != ContractStatus.Terminated || contract.ClosedOn is not { } date)
            {
                return;
            }

            foreach (var item in contract.Snapshot.Items)
            {
                var asset = await GetAsync<LeasedAssetView>(manager, AssetUrl(contract.Id, item.Index), ct);
                var reference = $"ДЕМО-ВЗВ-{item.Index + 1:D2}";
                asset = await StepAsync(asset, Operation(AssetOperation.RecoveryStarted, date, reference,
                    note: "Стороны согласовали возврат предмета. Назначен выезд на склад клиента."), ct);
                asset = await StepAsync(asset, Operation(AssetOperation.RecoveryVisit, date, $"{reference}-ВЫЕЗД",
                    location: "Минск, склад клиента", note: "Проверили бирку, комплектность и готовность к погрузке."), ct);
                asset = await StepAsync(asset, Operation(AssetOperation.Recovered, date, $"{reference}-АКТ",
                    location: "Минск, демонстрационный склад № 2"), ct);
                asset = await StepAsync(asset, Operation(AssetOperation.RecoveryExpense, date, $"{reference}-ТРАНСПОРТ", amount: 185, currency: "BYN",
                    note: "Доставка станка со склада клиента"), ct);
                asset = await StepAsync(asset, Operation(AssetOperation.Storage, date, $"{reference}-СКЛАД",
                    location: "Минск, демонстрационный склад № 2", note: "Принят на ответственное хранение", amount: 95, currency: "BYN"), ct);
                asset = await StepAsync(asset, Operation(AssetOperation.Valuation, date, $"{reference}-ОЦЕНКА", party: "ООО «Демо Оценка»",
                    amount: item.Cost - 2_500, currency: "BYN"), ct);
                if (item.Index == 1)
                {
                    await StepAsync(asset, Operation(AssetOperation.Sale, date, $"{reference}-ПРОДАЖА", party: "ООО «Демо Ремсервис»",
                        amount: item.Cost - 3_000, currency: "BYN", note: "Учебная запись о реализации станка"), ct);
                }
            }
        }

        private async Task<LeasedAssetView> StepAsync(LeasedAssetView asset, AssetOperationRequest request, CancellationToken ct)
        {
            if (!asset.Actions.Contains(request.Operation)
                || asset.History.Any(h => h.Details.Operation == request.Operation && h.Details.Reference == request.Reference))
            {
                return asset;
            }

            return await PostAsync<LeasedAssetView>(manager, $"{AssetUrl(asset.Asset.ContractId, asset.Asset.Index)}/operations", request, ct);
        }

        private async Task SeedInspectionAsync(LeasedAssetRow asset, DateOnly on, string location, CancellationToken ct)
        {
            using var form = new MultipartFormDataContent();
            var request = new RecordInspectionRequest(on, location, 48, "Демо-осмотр при передаче. На иллюстрациях показаны обязательные ракурсы.",
                new InspectionChecklist(InspectionReason.Handover, true, true, true, true));
            form.Add(new StringContent(JsonSerializer.Serialize(request, Json), Encoding.UTF8, "application/json"), "inspection");
            foreach (var view in new[] { InspectionPhotoView.Front, InspectionPhotoView.Rear, InspectionPhotoView.Interior, InspectionPhotoView.Odometer })
            {
                var name = $"{view}.png";
                var photo = typeof(DemoSeeder).Assembly.GetManifestResourceStream($"{typeof(DemoSeeder).Namespace}.InspectionFrames.{name}")
                    ?? throw new InvalidOperationException($"Нет демонстрационного кадра {name}.");
                var content = new StreamContent(photo);
                content.Headers.ContentType = new("image/png");
                form.Add(content, view.ToString(), name);
            }
            await SendAsync(manager.PostAsync($"{AssetUrl(asset.ContractId, asset.Index)}/inspections", form, ct), ct);
            _changed = true;
        }

        private static string AssetUrl(long contractId, int index) => $"/api/leasing-assets/{contractId}/{index}";

        private static AssetOperationRequest Operation(
            AssetOperation operation, DateOnly on, string reference, string? party = null, string? location = null, string? note = null,
            decimal? amount = null, string? currency = null, DateOnly? until = null, string? condition = null, InsurancePayer? payer = null) =>
            new(operation, on, reference, party, location, note, amount, until, null, condition, currency, payer);
    }
}
