using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Reference.Endpoints;
using ContractPage = LeaseCore.Contracts.Endpoints.PagedResult<LeaseCore.Contracts.Endpoints.ContractListItem>;

namespace LeaseCore.DemoSeed;

public sealed partial class DemoSeeder
{
    public const string FleetProductCode = "demo_fleet";
    private const string FleetColor = "demo_body_color";
    private const int FleetMaximum = 20;

    private sealed partial class OperationsSeed
    {
        private async Task SeedFleetAsync(AssetKind car, AssetKind equipment, PartyDto supplier, CancellationToken ct)
        {
            var fleetCar = await FleetCarAsync(car, ct);
            var productId = await FleetProductAsync(fleetCar, equipment, ct);

            var draftClient = await FleetClientAsync("Демо Городской Автопарк", "199000211", ct);
            var draft = await ApplicationAsync(productId, "20 Golf, массовое заполнение и вставка VIN",
                Application(draftClient.Id, FleetCars(fleetCar, supplier.Id, 1, FleetMaximum, filledVins: 4), "EUR", 36, 20, ScheduleType.Annuity), ct);

            var readyClient = await FleetClientAsync("Демо Курьерский Парк", "199000212", ct);
            var ready = await SubmitAndApproveAsync(await ApplicationAsync(productId, "6 Golf, выбор схемы оформления",
                Application(readyClient.Id, FleetCars(fleetCar, supplier.Id, 2, 6), "EUR", 36, 20, ScheduleType.Annuity), ct), ct);

            var individualClient = await FleetClientAsync("Демо Сервисный Парк", "199000213", ct);
            var individual = await ApplicationAsync(productId, "4 Golf, договор на каждый автомобиль",
                Application(individualClient.Id, FleetCars(fleetCar, supplier.Id, 3, 4), "EUR", 36, 20, ScheduleType.Annuity), ct);
            await BatchContractsAsync(individual, [new([0], 5), new([1], 12), new([2], 19), new([3], 26)], ct);

            var mixedClient = await FleetClientAsync("Демо Региональная Сеть", "199000214", ct);
            var machinerySupplier = await EnsurePartyAsync(Organization("ООО «Демо Промпоставка»", "199000216", "Орлов И. П.",
                PartyRoleKind.Partner, PartnerKind.Supplier), ct);
            var mixedItems = FleetCars(fleetCar, supplier.Id, 4, 4).Concat(
            [
                DemoMachine(equipment, "DEMO-PARK-M01", 42_000) with { SupplierId = machinerySupplier.Id },
                DemoMachine(equipment, "DEMO-PARK-M02", 36_000) with { SupplierId = machinerySupplier.Id },
                DemoMachine(equipment, "DEMO-PARK-M03", 58_000) with { SupplierId = machinerySupplier.Id },
            ]).ToArray();
            var mixed = await ApplicationAsync(productId, "Два подразделения автопарка и оборудование в трёх договорах",
                Application(mixedClient.Id, mixedItems, "EUR", 48, 25, ScheduleType.Differentiated), ct);
            await BatchContractsAsync(mixed, [new([0, 2], 7), new([1, 3], 14), new([4, 5, 6], 24)], ct);

            var mixedDraftClient = await FleetClientAsync("Демо Многопрофильный Парк", "199000218", ct);
            var machines = Enumerable.Range(1, 8).Select(i =>
            {
                var serial = FormattableString.Invariant($"DEMO-MIX-{i:D3}");
                var machine = DemoMachine(equipment, serial, 32_000 + i * 1_500) with { SupplierId = machinerySupplier.Id };
                if (i > 2)
                {
                    machine.Characteristics!["serial_number"] = null;
                }
                return machine;
            });
            var mixedDraft = await ApplicationAsync(productId, "12 Golf и 8 станков, раздельный импорт идентификаторов",
                Application(mixedDraftClient.Id, [.. FleetCars(fleetCar, supplier.Id, 7, 12, filledVins: 4), .. machines],
                    "EUR", 48, 25, ScheduleType.Differentiated), ct);

            var singleClient = await FleetClientAsync("Демо Мобильная Служба", "199000217", ct);
            var single = await ApplicationAsync(productId, "3 Golf, один договор на всю партию",
                Application(singleClient.Id, FleetCars(fleetCar, supplier.Id, 5, 3), "EUR", 24, 25, ScheduleType.Annuity), ct);
            await BatchContractsAsync(single, [new([0, 1, 2], 10)], ct);

            var limitClient = await FleetClientAsync("Демо Расширение Парка", "199000215", ct);
            var overLimit = await ApplicationAsync(productId, "21 Golf, превышение лимита продукта",
                Application(limitClient.Id, FleetCars(fleetCar, supplier.Id, 6, FleetMaximum + 1), "EUR", 36, 20, ScheduleType.Annuity), ct);

            if (_changed)
            {
                log.WriteLine($"Пакетный лизинг: {draft.Number} — заполнение партии, {ready.Number} — выбор схемы оформления, {overLimit.Number} — проверка лимита.");
                log.WriteLine($"Смешанный черновик {mixedDraft.Number}: 12 автомобилей и 8 станков для импорта VIN и заводских номеров.");
                log.WriteLine($"Договоры PARK-…: по одному на автомобиль ({individual.Number}), по группам ({mixed.Number}), один на всю партию ({single.Number}).");
            }
        }

        private async Task<AssetKind> FleetCarAsync(AssetKind car, CancellationToken ct)
        {
            using (var response = await admin.GetAsync($"/api/dictionaries/{FleetColor}", ct))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    await PostAsync<DictionaryDto>(admin, "/api/dictionaries", new CreateDictionaryRequest(FleetColor, "Цвет кузова (демо)", false), ct);
                }
                else
                {
                    await EnsureAsync(response, ct);
                }
            }

            var colors = await GetAsync<List<EntryDto>>(admin, $"/api/dictionaries/{FleetColor}/entries", ct);
            foreach (var (code, name, order) in new[] { ("white", "Белый", 1), ("blue", "Синий", 2), ("silver", "Серебристый", 3) })
            {
                if (colors.All(entry => entry.Code != code))
                {
                    await PostAsync<EntryDto>(admin, $"/api/dictionaries/{FleetColor}/entries",
                        new CreateEntryRequest(code, name, order, Opened, null, null), ct);
                }
            }

            var models = await GetAsync<List<EntryDto>>(admin, "/api/dictionaries/car_models/entries", ct);
            if (models.All(entry => entry.Code != "vw_golf"))
            {
                var brand = models.Single(entry => entry.Code == "volkswagen");
                await PostAsync<EntryDto>(admin, "/api/dictionaries/car_models/entries",
                    new CreateEntryRequest("vw_golf", "Golf", models.Max(entry => entry.SortOrder) + 1, Opened, null, brand.Id), ct);
            }

            var color = await seed.CharacteristicAsync(admin, new SaveCharacteristicRequest(
                FleetColor, "Цвет кузова", CharacteristicType.Dictionary, FleetColor, null, null, false, null), ct);
            return await AssetTypeAsync(admin, "demo_fleet_car", "Автомобиль автопарка", car.TypeId,
                [new DraftItemRequest(color.Id, true, "Кузов")], ct);
        }

        private async Task<long> FleetProductAsync(AssetKind car, AssetKind equipment, CancellationToken ct)
        {
            var product = (await GetAsync<List<ProductDto>>(owner, "/api/products", ct)).SingleOrDefault(p => p.Code == FleetProductCode);
            if (product?.ActiveVersionId is not null)
            {
                return product.Id;
            }

            product ??= await PostAsync<ProductDto>(owner, "/api/products",
                new CreateProductRequest(FleetProductCode, "Пакетный лизинг (демо)"), ct);
            var form = await ScenarioFormAsync(ct);
            var terms = new ProductTerms
            {
                AssetTypeIds = [car.TypeId, equipment.TypeId],
                ClientTypes = [ClientType.Organization],
                Currencies = ["EUR"],
                ScheduleTypes = [ScheduleType.Annuity, ScheduleType.Differentiated],
                Rate = Pricing.Fixed(12),
                AdvancePercent = new NumberRange(10, 50),
                BuyoutPercent = 1,
                ContractNumberMask = "PARK-{ГГГГ}-{СЧЁТЧИК:5}",
            };
            var countRule = new EligibilityRule("fleet_size", "Размер партии", null,
                $"[app.itemCount] >= 2 and [app.itemCount] <= {FleetMaximum}", $"В заявлении должно быть от 2 до {FleetMaximum} предметов.");
            await SendAsync(owner.PutAsJsonAsync($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms, form, [countRule]), Json, ct), ct);
            await PostAsync<ProductVersionDto>(owner, $"/api/products/{product.Id}/draft/publish", new PublishProductRequest(Opened, null), ct);
            return product.Id;
        }

        private async Task<PartyDto> FleetClientAsync(string name, string unp, CancellationToken ct)
        {
            var client = await EnsurePartyAsync(Organization($"ООО «{name}»", unp, "Миронов А. В.", PartyRoleKind.Client), ct);
            await EnsureComplianceAsync([client], ct);
            return client;
        }

        private async Task BatchContractsAsync(ApplicationDto application, IReadOnlyList<ContractGroup> groups, CancellationToken ct)
        {
            var existing = await GetAsync<ContractPage>(manager, $"/api/contracts?applicationId={application.Id}", ct);
            if (existing.Total != 0)
            {
                return;
            }

            application = await SubmitAndApproveAsync(application, ct);
            if (application.Status == ApplicationStatus.Approved)
            {
                await PostAsync<ContractBatchResult>(manager, "/api/contracts/conclusion-batch",
                    new ConcludeContractBatchRequest(application.Id, today, groups), ct);
            }
        }

        private static LeaseItem[] FleetCars(AssetKind kind, long supplierId, int series, int count, int? filledVins = null) =>
            Enumerable.Range(1, count).Select(i => Item(kind, 24_600, supplierId, new JsonObject
            {
                ["vin"] = i <= (filledVins ?? count) ? FormattableString.Invariant($"WVW00000DEMX{series:D2}{i:D3}") : null,
                ["year"] = 2025, ["used"] = false, ["car_brand"] = "volkswagen", ["car_model"] = "vw_golf",
                ["fuel"] = "petrol", ["engine_volume"] = 1.5m, ["power_hp"] = 150,
                [FleetColor] = i switch { 3 => "blue", 4 => "silver", _ => "white" },
            })).ToArray();
    }
}
