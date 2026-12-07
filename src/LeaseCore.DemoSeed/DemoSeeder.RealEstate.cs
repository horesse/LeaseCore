using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Parties.Domain;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;

namespace LeaseCore.DemoSeed;

public sealed partial class DemoSeeder
{
    public const string RealEstateProductCode = "demo_real_estate";

    private sealed partial class OperationsSeed
    {
        private async Task SeedRealEstateAsync(CancellationToken ct)
        {
            var cadastral = await seed.CharacteristicAsync(admin, new SaveCharacteristicRequest(
                "demo_cadastral_number", "Кадастровый номер", CharacteristicType.String, null, null, "Учебный идентификатор",
                false, new CharacteristicRules { MaxLength = 50, Unique = true }), ct);
            var address = await seed.CharacteristicAsync(admin, new SaveCharacteristicRequest(
                "demo_property_address", "Адрес объекта", CharacteristicType.String, null, null, null,
                false, new CharacteristicRules { MaxLength = 200 }), ct);
            var area = await seed.CharacteristicAsync(admin, new SaveCharacteristicRequest(
                "demo_property_area", "Площадь", CharacteristicType.Decimal, null, "м²", null,
                false, new CharacteristicRules { Min = 0.01m, Scale = 2 }), ct);
            var floor = await seed.CharacteristicAsync(admin, new SaveCharacteristicRequest(
                "demo_office_floor", "Этаж", CharacteristicType.Integer, null, null, null, false, null), ct);
            var height = await seed.CharacteristicAsync(admin, new SaveCharacteristicRequest(
                "demo_warehouse_clear_height", "Рабочая высота", CharacteristicType.Decimal, null, "м", null,
                false, new CharacteristicRules { Min = 0.1m, Scale = 2 }), ct);

            var operations = AssetOperationsConfiguration.General with { IdentifierCharacteristic = cadastral.Code };
            var property = await AssetTypeAsync(admin, "demo_commercial_property", "Коммерческая недвижимость", null,
                [new(cadastral.Id, true, "Объект"), new(address.Id, true, "Объект"), new(area.Id, true, "Объект")], ct, operations);
            var office = await AssetTypeAsync(admin, "demo_office_property", "Офисное помещение", property.TypeId,
                [new(floor.Id, true, "Помещение")], ct, operations);
            var warehouse = await AssetTypeAsync(admin, "demo_warehouse_property", "Складское помещение", property.TypeId,
                [new(height.Id, true, "Помещение")], ct, operations);
            var productId = await RealEstateProductAsync(office, warehouse, ct);

            var client = await EnsurePartyAsync(Organization("ООО «Демо Бизнес Недвижимость»", "199000221", "Лескова Н. В.",
                PartyRoleKind.Client), ct);
            var supplier = await EnsurePartyAsync(Organization("ООО «Демо Коммерческие Помещения»", "199000222", "Усов А. О.",
                PartyRoleKind.Partner, PartnerKind.Supplier), ct);
            await EnsureComplianceAsync([client], ct);

            var application = await ApplicationAsync(productId, "Три офиса и два склада в двух договорах",
                Application(client.Id,
                [
                    Premises(office, "DEMO-CAD-001", "Минск, демо-квартал «Северный», офис 201", 145.5m, 420_000, floor.Code, 2),
                    Premises(warehouse, "DEMO-CAD-002", "Минский район, демо-логопарк «Восточный», блок А", 1_240.5m, 1_480_000, height.Code, 8.5m),
                    Premises(office, "DEMO-CAD-003", "Минск, демо-квартал «Северный», офис 302", 186.75m, 535_000, floor.Code, 3),
                    Premises(warehouse, "DEMO-CAD-004", "Минский район, демо-логопарк «Восточный», блок Б", 920m, 1_050_000, height.Code, 7m),
                    Premises(office, "DEMO-CAD-005", "Минск, демо-квартал «Северный», офис 405", 212m, 610_000, floor.Code, 4),
                ], "BYN", 60, 30, ScheduleType.Differentiated), ct);
            await BatchContractsAsync(application, [new([0, 2, 4], 10), new([1, 3], 22)], ct);
            if (_changed)
            {
                log.WriteLine($"Коммерческая недвижимость: {application.Number}, три офиса и два склада, договоры ESTATE-…");
            }

            LeaseItem Premises(AssetKind kind, string number, string location, decimal squareMeters, decimal price, string field, JsonNode value) =>
                Item(kind, price, supplier.Id, new JsonObject
                {
                    [cadastral.Code] = number,
                    [address.Code] = location,
                    [area.Code] = squareMeters,
                    [field] = value,
                });
        }

        private async Task<long> RealEstateProductAsync(AssetKind office, AssetKind warehouse, CancellationToken ct)
        {
            var product = (await GetAsync<List<ProductDto>>(owner, "/api/products", ct)).SingleOrDefault(p => p.Code == RealEstateProductCode);
            if (product?.ActiveVersionId is not null)
            {
                return product.Id;
            }

            product ??= await PostAsync<ProductDto>(owner, "/api/products",
                new CreateProductRequest(RealEstateProductCode, "Коммерческая недвижимость (демо)"), ct);
            var form = await ScenarioFormAsync(ct);
            var terms = new ProductTerms
            {
                AssetTypeIds = [office.TypeId, warehouse.TypeId],
                ClientTypes = [ClientType.Organization],
                Currencies = ["BYN"],
                ScheduleTypes = [ScheduleType.Annuity, ScheduleType.Differentiated],
                TermMonths = new NumberRange(24, 84),
                AdvancePercent = new NumberRange(20, 50),
                Rate = Pricing.Fixed(13.5m),
                BuyoutPercent = 1,
                ContractNumberMask = "ESTATE-{ГГГГ}-{СЧЁТЧИК:5}",
            };
            await SendAsync(owner.PutAsJsonAsync($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms, form, []), Json, ct), ct);
            await PostAsync<ProductVersionDto>(owner, $"/api/products/{product.Id}/draft/publish", new PublishProductRequest(Opened, null), ct);
            return product.Id;
        }
    }
}
