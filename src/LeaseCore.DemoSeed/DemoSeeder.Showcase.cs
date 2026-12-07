using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.DemoSeed;

/// <summary>
/// (вне ТЗ) The showcase of the configurable catalog beyond scenarios E1–E7: three more products whose rates, advances,
/// commissions and eligibility rules are NCalc formulas over characteristics, coefficient tables from reference data
/// (<c>lookup</c>), an index + margin rate, additional application fields, product versions and asset types with
/// inheritance, dependent dictionaries (марка → модель), conditional and computed characteristics. Every product
/// comes with clients, applications in different states and a contract with a payment.
/// </summary>
public sealed partial class DemoSeeder
{
    public const string AutoProductCode = "auto";

    public const string EquipmentProductCode = "equipment";

    public const string TruckProductCode = "trucks";

    private sealed record Entry(string Code, string Name, string? Parent = null, decimal? Value = null);

    private sealed record AssetKind(long TypeId, long SchemaVersionId);

    private sealed record Showcase(AssetKind Car, AssetKind Truck, AssetKind Equipment, long RegionId, long StaffId);

    private async Task SeedShowcaseAsync(HttpClient admin, IReadOnlySet<string> existing, CancellationToken ct)
    {
        var showcase = await SeedShowcaseCatalogAsync(admin, ct);
        using var owner = await login("product.owner");
        using var minsk = await login("minsk1.manager");
        using var gomel = await login("gomel1.manager");
        using var officer = await login("compliance");
        using var accountant = await login("accountant");

        if (!existing.Contains(AutoProductCode))
        {
            var auto = await SeedAutoProductAsync(owner, showcase, ct);
            await SeedAutoClientsAsync(minsk, officer, accountant, auto, showcase.Car, ct);
        }

        if (!existing.Contains(TruckProductCode))
        {
            var trucks = await SeedTruckProductAsync(owner, showcase, ct);
            await SeedTruckClientsAsync(minsk, officer, accountant, trucks, showcase.Truck, ct);
        }

        if (!existing.Contains(EquipmentProductCode))
        {
            var equipment = await SeedEquipmentProductAsync(owner, showcase, ct);
            await SeedEquipmentClientsAsync(minsk, gomel, officer, accountant, equipment, showcase.Equipment, ct);
        }
    }

    private async Task<Showcase> SeedShowcaseCatalogAsync(HttpClient admin, CancellationToken ct)
    {
        log.WriteLine("НСИ: марки и модели, топливо, опции, классы оборудования, области и таблицы коэффициентов.");
        var insurers = await GetAsync<List<EntryDto>>(admin, "/api/dictionaries/insurers/entries", ct);
        if (insurers.All(e => e.Code != "demo"))
            await SendAsync(admin.PostAsJsonAsync("/api/dictionaries/insurers/entries",
                new CreateEntryRequest("demo", "ООО «Демо Страхование»", 10, Opened, null, null), Json, ct), ct);
        await DictionaryAsync(admin, "fuel", "Тип топлива", false,
            [new("petrol", "Бензин"), new("diesel", "Дизель"), new("hybrid", "Гибрид"), new("electric", "Электро")], ct);
        await DictionaryAsync(admin, "car_brands", "Марки легковых автомобилей", false,
            [new("volkswagen", "Volkswagen"), new("skoda", "Škoda"), new("toyota", "Toyota"), new("geely", "Geely")], ct);

        // CHR-6: a dependent dictionary lists the models under entries with the codes of the brands.
        await DictionaryAsync(admin, "car_models", "Модели легковых автомобилей", true,
        [
            new("volkswagen", "Volkswagen"), new("vw_polo", "Polo", "volkswagen"), new("vw_tiguan", "Tiguan", "volkswagen"), new("vw_id4", "ID.4", "volkswagen"),
            new("skoda", "Škoda"), new("skoda_octavia", "Octavia", "skoda"), new("skoda_kodiaq", "Kodiaq", "skoda"),
            new("toyota", "Toyota"), new("toyota_camry", "Camry", "toyota"), new("toyota_rav4", "RAV4", "toyota"),
            new("geely", "Geely"), new("geely_coolray", "Coolray", "geely"), new("geely_monjaro", "Monjaro", "geely"), new("geely_ex5", "EX5", "geely"),
        ], ct);
        await DictionaryAsync(admin, "car_options", "Опции автомобиля", false,
            [new("navigation", "Навигация"), new("panoramic_roof", "Панорамная крыша"), new("heated_seats", "Подогрев сидений"), new("towbar", "Фаркоп")], ct);
        await DictionaryAsync(admin, "truck_brands", "Марки грузовой техники", false,
            [new("maz", "МАЗ"), new("volvo", "Volvo"), new("man", "MAN"), new("scania", "Scania")], ct);
        await BrandCountriesAsync(admin, ct);
        await DictionaryAsync(admin, "equipment_class", "Класс оборудования", false,
        [
            new("metalworking", "Металлообработка"), new("woodworking", "Деревообработка"), new("medical", "Медицинское"),
            new("food", "Пищевое"), new("printing", "Полиграфическое"),
        ], ct);
        Entry[] regions =
        [
            new("minsk", "г. Минск"), new("minsk_region", "Минская область"), new("brest", "Брестская область"), new("vitebsk", "Витебская область"),
            new("gomel", "Гомельская область"), new("grodno", "Гродненская область"), new("mogilev", "Могилёвская область"),
        ];
        await DictionaryAsync(admin, "by_regions", "Области Беларуси", false, regions, ct);

        // FRM-10: tables of coefficients are dictionaries whose entries carry a value; lookup() reads them by entry code.
        await DictionaryAsync(admin, "rate_brand", "Коэффициент ставки по марке", false,
            [new("volkswagen", "Volkswagen", Value: 1m), new("skoda", "Škoda", Value: 0.95m), new("toyota", "Toyota", Value: 0.9m), new("geely", "Geely", Value: 1.1m)], ct);
        await DictionaryAsync(admin, "advance_equipment", "Минимальный аванс по классу оборудования, %", false,
        [
            new("metalworking", "Металлообработка", Value: 15), new("woodworking", "Деревообработка", Value: 20), new("medical", "Медицинское", Value: 10),
            new("food", "Пищевое", Value: 15), new("printing", "Полиграфическое", Value: 25),
        ], ct);
        await DictionaryAsync(admin, "commission_region", "Коэффициент комиссии по области", false,
            [.. regions.Select(r => r with { Value = r.Code is "minsk" or "minsk_region" ? 1m : r.Code is "gomel" or "mogilev" ? 0.8m : 0.9m })], ct);

        log.WriteLine("Каталог: «Транспорт» с наследниками «Легковой автомобиль» и «Грузовой транспорт», «Оборудование».");
        var vin = await CharacteristicAsync(admin, new SaveCharacteristicRequest("vin", "VIN", CharacteristicType.String, null, null,
            "17 знаков без I, O и Q", false, new CharacteristicRules { MinLength = 17, MaxLength = 17, Pattern = "^[A-HJ-NPR-Z0-9]{17}$", Unique = true }), ct);
        var year = await CharacteristicAsync(admin, new SaveCharacteristicRequest("year", "Год выпуска", CharacteristicType.Integer, null, null, null, false,
            new CharacteristicRules { Min = 1990, Max = 2100 }), ct);
        var age = await CharacteristicAsync(admin, new SaveCharacteristicRequest("age", "Возраст", CharacteristicType.Integer, null, "лет", null, false,
            new CharacteristicRules { Min = 0 }), ct);
        var used = await CharacteristicAsync(admin, new SaveCharacteristicRequest("used", "Был в эксплуатации", CharacteristicType.Boolean, null, null, null, false, null), ct);
        var mileage = await CharacteristicAsync(admin, new SaveCharacteristicRequest("mileage", "Пробег", CharacteristicType.Integer, null, "км", null, false,
            new CharacteristicRules { Min = 0 }), ct);
        var brand = await CharacteristicAsync(admin, new SaveCharacteristicRequest("car_brand", "Марка", CharacteristicType.Dictionary, "car_brands", null, null, false, null), ct);
        var model = await CharacteristicAsync(admin, new SaveCharacteristicRequest("car_model", "Модель", CharacteristicType.Dictionary, "car_models", null, null, false, null), ct);
        var fuel = await CharacteristicAsync(admin, new SaveCharacteristicRequest("fuel", "Тип топлива", CharacteristicType.Dictionary, "fuel", null, null, false, null), ct);
        var engine = await CharacteristicAsync(admin, new SaveCharacteristicRequest("engine_volume", "Объём двигателя", CharacteristicType.Decimal, null, "л", null, false,
            new CharacteristicRules { Min = 0.6m, Max = 8, Scale = 1 }), ct);
        var battery = await CharacteristicAsync(admin, new SaveCharacteristicRequest("battery_kwh", "Ёмкость батареи", CharacteristicType.Decimal, null, "кВт·ч", null, false,
            new CharacteristicRules { Min = 1, Max = 200, Scale = 1 }), ct);
        var power = await CharacteristicAsync(admin, new SaveCharacteristicRequest("power_hp", "Мощность", CharacteristicType.Integer, null, "л. с.", null, false,
            new CharacteristicRules { Min = 30, Max = 1000 }), ct);
        var options = await CharacteristicAsync(admin, new SaveCharacteristicRequest("car_options", "Опции", CharacteristicType.MultiDictionary, "car_options", null, null, false, null), ct);
        var truckBrand = await CharacteristicAsync(admin, new SaveCharacteristicRequest("truck_brand", "Марка техники", CharacteristicType.Dictionary, "truck_brands", null, null, false, null), ct);
        var payload = await CharacteristicAsync(admin, new SaveCharacteristicRequest("payload", "Грузоподъёмность", CharacteristicType.Decimal, null, "т", null, false,
            new CharacteristicRules { Min = 0.5m, Max = 60, Scale = 1 }), ct);
        var axles = await CharacteristicAsync(admin, new SaveCharacteristicRequest("axles", "Количество осей", CharacteristicType.Integer, null, null, null, false,
            new CharacteristicRules { Min = 2, Max = 5 }), ct);
        var fridge = await CharacteristicAsync(admin, new SaveCharacteristicRequest("refrigerator", "Рефрижератор", CharacteristicType.Boolean, null, null, null, false, null), ct);
        var fridgeTemp = await CharacteristicAsync(admin, new SaveCharacteristicRequest("fridge_temp", "Температурный режим", CharacteristicType.Integer, null, "°C", null, false,
            new CharacteristicRules { Min = -30, Max = 15 }), ct);
        var equipmentClass = await CharacteristicAsync(admin, new SaveCharacteristicRequest("equipment_class", "Класс оборудования", CharacteristicType.Dictionary, "equipment_class", null, null, false, null), ct);
        var manufacturer = await CharacteristicAsync(admin, new SaveCharacteristicRequest("manufacturer", "Производитель", CharacteristicType.String, null, null, null, false,
            new CharacteristicRules { MaxLength = 200 }), ct);
        var serial = await CharacteristicAsync(admin, new SaveCharacteristicRequest("serial_number", "Заводской номер", CharacteristicType.String, null, null, null, false,
            new CharacteristicRules { MaxLength = 50, Unique = true }), ct);
        var manufactured = await CharacteristicAsync(admin, new SaveCharacteristicRequest("manufactured", "Дата выпуска", CharacteristicType.Date, null, null, null, false, null), ct);
        var ageMonths = await CharacteristicAsync(admin, new SaveCharacteristicRequest("age_months", "Возраст", CharacteristicType.Integer, null, "мес.", null, false,
            new CharacteristicRules { Min = 0 }), ct);
        var hours = await CharacteristicAsync(admin, new SaveCharacteristicRequest("operating_hours", "Наработка", CharacteristicType.Integer, null, "моточасов", null, false,
            new CharacteristicRules { Min = 0 }), ct);
        var region = await CharacteristicAsync(admin, new SaveCharacteristicRequest("region", "Область эксплуатации", CharacteristicType.Dictionary, "by_regions", null, null, false, null), ct);
        var staff = await CharacteristicAsync(admin, new SaveCharacteristicRequest("staff_count", "Численность работников", CharacteristicType.Integer, null, "чел.", null, false,
            new CharacteristicRules { Min = 1 }), ct);

        const string WhenUsed = "coalesce([item.chr.used], false)";
        var transport = await AssetTypeAsync(admin, "transport", "Транспорт", null,
        [
            new(vin.Id, true, "Идентификация"),
            new(year.Id, true, "Выпуск"),
            new(age.Id, false, "Выпуск", Formula: "year([app.date]) - [item.chr.year]"),
            new(used.Id, false, "Состояние"),
            new(mileage.Id, false, "Состояние", VisibleWhen: WhenUsed, RequiredWhen: WhenUsed),
        ], ct, new AssetOperationsConfiguration(true, true, true, true, AssetInspectionMode.Vehicle, "vin", []));
        var car = await AssetTypeAsync(admin, "car", "Легковой автомобиль", transport.TypeId,
        [
            new(brand.Id, true, "Модель"),
            new(model.Id, true, "Модель", DependsOn: brand.Code),
            new(fuel.Id, true, "Двигатель"),
            new(engine.Id, false, "Двигатель", VisibleWhen: "[item.chr.fuel] != 'electric'", RequiredWhen: "in([item.chr.fuel], 'petrol', 'diesel', 'hybrid')"),
            new(battery.Id, false, "Двигатель", VisibleWhen: "in([item.chr.fuel], 'electric', 'hybrid')", RequiredWhen: "[item.chr.fuel] == 'electric'"),
            new(power.Id, false, "Двигатель"),
            new(options.Id, false, "Комплектация"),
        ], ct);
        var truck = await AssetTypeAsync(admin, "truck", "Грузовой транспорт", transport.TypeId,
        [
            new(truckBrand.Id, true, "Модель"),
            new(payload.Id, true, "Кузов"),
            new(axles.Id, false, "Кузов"),
            new(fridge.Id, false, "Кузов"),
            new(fridgeTemp.Id, false, "Кузов", VisibleWhen: "coalesce([item.chr.refrigerator], false)", RequiredWhen: "coalesce([item.chr.refrigerator], false)"),
        ], ct);
        var equipment = await AssetTypeAsync(admin, "equipment", "Оборудование", null,
        [
            new(equipmentClass.Id, true, "Оборудование"),
            new(manufacturer.Id, true, "Оборудование"),
            new(serial.Id, true, "Оборудование"),
            new(manufactured.Id, true, "Выпуск"),
            new(ageMonths.Id, false, "Выпуск", Formula: "monthsBetween([item.chr.manufactured], [app.date])"),
            new(used.Id, false, "Состояние"),
            new(hours.Id, false, "Состояние", VisibleWhen: WhenUsed, RequiredWhen: WhenUsed),
        ], ct, AssetOperationsConfiguration.General with { IdentifierCharacteristic = serial.Code });

        return new Showcase(car, truck, equipment, region.Id, staff.Id);
    }

    private async Task<long> SeedAutoProductAsync(HttpClient owner, Showcase showcase, CancellationToken ct)
    {
        log.WriteLine("Продукт «Автолизинг»: ставка по марке из таблицы, скидка на электромобили, аванс по возрасту, три версии.");
        var product = await ReadAsync<ProductDto>(await owner.PostAsJsonAsync("/api/products", new CreateProductRequest(AutoProductCode, "Автолизинг"), Json, ct), ct);
        var v1 = new ProductTerms
        {
            AssetTypeIds = [showcase.Car.TypeId],
            ClientTypes = [ClientType.Individual, ClientType.Entrepreneur],
            Currencies = ["BYN", "EUR", "USD"],
            TermMonths = new NumberRange(12, 84),
            AdvancePercent = new NumberRange(10, 60),
            Amounts = [new AmountLimit("BYN", 5_000, 350_000), new AmountLimit("EUR", 2_000, 100_000), new AmountLimit("USD", 2_000, 110_000)],
            ScheduleTypes = [ScheduleType.Annuity, ScheduleType.Differentiated],
            BuyoutPercent = 1,
            Rate = new Pricing(PricingKind.Formula, 14, Expression: "round([product.baseRate] * lookup('rate_brand', [item.chr.car_brand]), 2)"),
            Advance = Pricing.Fixed(10),
            Commission = Pricing.Fixed(1),
            ContractNumberMask = "{ПРОДУКТ}-{ГГ}{ММ}-{СЧЁТЧИК:5}",
        };
        EligibilityRule[] v1Rules =
        [
            new("age_limit", "Возраст к концу срока", null, "[item.chr.age] + [app.term] / 12 <= 10",
                "К концу договора автомобилю должно быть не больше 10 лет."),
            new("individual_byn", "Валюта для физлиц", "[client.type] == 'Individual'", "[app.currency] == 'BYN'",
                "Физическим лицам лизинг только в белорусских рублях."),
        ];
        await SendAsync(owner.PutAsJsonAsync($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(v1, new ApplicationForm(), v1Rules), Json, ct), ct);
        await SendAsync(owner.PostAsJsonAsync($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(Opened, null), Json, ct), ct);

        // PRD-4, PRD-6: the second version, in force for the last month, lowers the base rate, adds the discount for
        // electric cars, the surcharge for long terms and the advance of used cars; the diff of the versions shows it.
        var v2 = v1 with
        {
            Rate = new Pricing(PricingKind.Formula, 13, Expression:
                "round([product.baseRate] * lookup('rate_brand', [item.chr.car_brand]) + if([item.chr.fuel] == 'electric', -3, 0) + if([app.term] > 48, 1.5, 0), 2)"),
            Advance = new Pricing(PricingKind.Formula, 10, Expression:
                "if(coalesce([item.chr.used], false), max(20, [product.baseAdvance] + [item.chr.age] * 2), [product.baseAdvance])"),
            Commission = new Pricing(PricingKind.Formula, 1, Expression:
                "if([client.type] == 'Individual', 0, [product.baseCommission]) + if([app.currency] != 'BYN', 0.5, 0)"),
        };
        EligibilityRule[] v2Rules =
        [
            .. v1Rules,
            new("mileage", "Пробег", "coalesce([item.chr.used], false)", "coalesce([item.chr.mileage], 0) <= 150000",
                "Автомобили с пробегом больше 150 000 км не финансируем."),
            new("ev_battery", "Батарея электромобиля", "[item.chr.fuel] == 'electric'", "coalesce([item.chr.battery_kwh], 0) >= 40",
                "Электромобиль с батареей меньше 40 кВт·ч не финансируем."),
        ];
        await SendAsync(owner.PostAsJsonAsync($"/api/products/{product.Id}/draft", new { }, Json, ct), ct);
        await SendAsync(owner.PutAsJsonAsync($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(v2, new ApplicationForm(), v2Rules), Json, ct), ct);
        await SendAsync(owner.PostAsJsonAsync($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(today.AddMonths(-1), null), Json, ct), ct);

        // The third version stays a draft: a longer term and a lower rate the product owner has not published yet.
        await SendAsync(owner.PostAsJsonAsync($"/api/products/{product.Id}/draft", new { }, Json, ct), ct);
        await SendAsync(owner.PutAsJsonAsync($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(
            v2 with { TermMonths = new NumberRange(12, 96), Rate = v2.Rate with { Value = 12.5m } }, new ApplicationForm(), v2Rules), Json, ct), ct);

        await UploadTemplateAsync(owner, product.Id, "Договор лизинга автомобиля", [("VIN", "vin"), ("Марка", "car_brand"), ("Модель", "car_model"), ("Год", "year")], ct);
        return product.Id;
    }

    private async Task<long> SeedTruckProductAsync(HttpClient owner, Showcase showcase, CancellationToken ct)
    {
        log.WriteLine("Продукт «Грузовой транспорт»: надбавки за тоннаж, рефрижератор и рубли, аванс по возрасту, сезонный график.");
        var product = await ReadAsync<ProductDto>(await owner.PostAsJsonAsync("/api/products", new CreateProductRequest(TruckProductCode, "Грузовой транспорт"), Json, ct), ct);
        var terms = new ProductTerms
        {
            AssetTypeIds = [showcase.Truck.TypeId],
            ClientTypes = [ClientType.Entrepreneur, ClientType.Organization],
            Currencies = ["EUR", "USD", "BYN"],
            TermMonths = new NumberRange(12, 60),
            AdvancePercent = new NumberRange(15, 50),
            Amounts = [new AmountLimit("EUR", 20_000, 1_000_000), new AmountLimit("USD", 20_000, 1_100_000)],
            ScheduleTypes = [ScheduleType.Annuity, ScheduleType.Seasonal, ScheduleType.Differentiated],
            SeasonalCoefficients = [0.8m, 0.8m, 1, 1, 1, 1, 1, 1, 1.2m, 1.2m, 1.2m, 0.8m],
            BuyoutPercent = 1,
            Rate = new Pricing(PricingKind.Formula, 11, Expression:
                "[product.baseRate] + if([item.chr.payload] > 20, 1, 0) + if(coalesce([item.chr.refrigerator], false), 0.5, 0) + if(in([app.currency], 'EUR', 'USD'), 0, 4)"),
            Advance = new Pricing(PricingKind.Formula, 15, Expression:
                "if([item.chr.age] > 5, 30, if([item.chr.age] > 2, 20, [product.baseAdvance]))"),
            Commission = Pricing.Fixed(1),
            PenaltyRatePerDay = 0.15m,
            ContractNumberMask = "TRK-{ГГГГ}-{СЧЁТЧИК:4}",
        };
        EligibilityRule[] rules =
        [
            new("seasonal_term", "Сезонный график", "[app.scheduleType] == 'Seasonal'", "[app.term] >= 24",
                "Сезонный график доступен на срок от 24 месяцев."),
            new("heavy_advance", "Тяжёлая техника", "[item.chr.payload] > 25", "[app.advance] >= 25",
                "Для техники грузоподъёмностью больше 25 т аванс не меньше 25%."),
            new("fleet_org", "Крупный парк", "[app.cost] > 500000", "[client.type] == 'Organization'",
                "Парк дороже 500 000 финансируем только юридическим лицам."),
        ];
        await SendAsync(owner.PutAsJsonAsync($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms, new ApplicationForm(), rules), Json, ct), ct);
        await SendAsync(owner.PostAsJsonAsync($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(Opened, null), Json, ct), ct);
        await UploadTemplateAsync(owner, product.Id, "Договор лизинга грузового транспорта",
            [("VIN", "vin"), ("Марка", "truck_brand"), ("Грузоподъёмность, т", "payload"), ("Год", "year")], ct);
        return product.Id;
    }

    private async Task<long> SeedEquipmentProductAsync(HttpClient owner, Showcase showcase, CancellationToken ct)
    {
        log.WriteLine("Продукт «Оборудование для бизнеса»: ставка рефинансирования + маржа, аванс и комиссия из таблиц, вознаграждение агента.");
        var product = await ReadAsync<ProductDto>(await owner.PostAsJsonAsync("/api/products", new CreateProductRequest(EquipmentProductCode, "Оборудование для бизнеса"), Json, ct), ct);
        var terms = new ProductTerms
        {
            AssetTypeIds = [showcase.Equipment.TypeId],
            ClientTypes = [ClientType.Entrepreneur, ClientType.Organization],
            Currencies = ["BYN"],
            TermMonths = new NumberRange(12, 60),
            AdvancePercent = new NumberRange(5, 50),
            Amounts = [new AmountLimit("BYN", 10_000, 1_500_000)],
            ScheduleTypes = [ScheduleType.Annuity, ScheduleType.Differentiated],
            Rate = new Pricing(PricingKind.IndexMargin, 4.5m, IndexCode: "refinancing"),
            Advance = new Pricing(PricingKind.Formula, 10, Expression: "max([product.baseAdvance], lookup('advance_equipment', [item.chr.equipment_class]))"),
            Commission = new Pricing(PricingKind.Formula, 1, Expression:
                "round(if([app.amount] > 200000, 0.5, [product.baseCommission]) * lookup('commission_region', [app.chr.region]), 2)"),
            AgentFeePercent = 1.5m,
            ContractNumberMask = "EQ-{ГГГГ}-{СЧЁТЧИК:5}",
        };
        var form = new ApplicationForm
        {
            Sections =
            [
                new(FormSection.Client, 1, true, true),
                new(FormSection.Items, 2, true, true),
                new(FormSection.Terms, 3, true, true),
                new(FormSection.Extra, 4, true, false),
                new(FormSection.Participants, 5, true, false),
                new(FormSection.Files, 6, true, false),
            ],
            ExtraFields = [new ExtraField(showcase.RegionId, "region", 1, true, "Место эксплуатации"), new ExtraField(showcase.StaffId, "staff_count", 2, false, "О клиенте")],
        };
        EligibilityRule[] rules =
        [
            new("medical_org", "Медицинское оборудование", "[item.chr.equipment_class] == 'medical'", "[client.type] == 'Organization'",
                "Медицинское оборудование финансируем только юридическим лицам."),
            new("used_age", "Возраст б/у оборудования", "coalesce([item.chr.used], false)", "monthsBetween([item.chr.manufactured], [app.date]) <= 84",
                "Бывшее в эксплуатации оборудование должно быть не старше 7 лет."),
            new("short_term", "Срок по классу", "in([item.chr.equipment_class], 'printing', 'woodworking')", "[app.term] <= 48",
                "Полиграфическое и деревообрабатывающее оборудование — на срок не больше 48 месяцев."),
        ];
        await SendAsync(owner.PutAsJsonAsync($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms, form, rules), Json, ct), ct);
        await SendAsync(owner.PostAsJsonAsync($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(Opened, null), Json, ct), ct);
        await UploadTemplateAsync(owner, product.Id, "Договор лизинга оборудования",
            [("Класс", "equipment_class"), ("Производитель", "manufacturer"), ("Заводской номер", "serial_number")], ct);
        return product.Id;
    }

    private async Task SeedAutoClientsAsync(
        HttpClient minsk, HttpClient officer, HttpClient accountant, long productId, AssetKind car, CancellationToken ct)
    {
        log.WriteLine("Автолизинг (Минск-1): договор с физлицом, заявление ИП на рассмотрении, черновик с нарушенными правилами.");
        var dealer = await PartyAsync(minsk, Organization("ООО «Автоцентр Запад»", "190000066", "Новиков Н. Н.", PartyRoleKind.Partner, PartnerKind.Supplier,
            street: "ул. Автомобильная, 5"), ct);
        var petrova = await PartyAsync(minsk, Person("Петрова", "Мария", "Сергеевна", "MP2345671"), ct);
        var kuznetsov = await PartyAsync(minsk, Person("Кузнецов", "Андрей", "Петрович", "MP3456782", unp: "190000077"), ct);
        var smirnov = await PartyAsync(minsk, Person("Смирнов", "Алексей", "Викторович", "MP4567893"), ct);
        await ApproveComplianceAsync(officer, [petrova, kuznetsov], ct);

        var rav4 = Item(car, 95_000, dealer.Id, new JsonObject
        {
            ["vin"] = "JTMW43FV10D123456",
            ["year"] = today.Year - 1,
            ["used"] = false,
            ["car_brand"] = "toyota",
            ["car_model"] = "toyota_rav4",
            ["fuel"] = "petrol",
            ["engine_volume"] = 2.0m,
            ["power_hp"] = 175,
            ["car_options"] = new JsonArray("navigation", "heated_seats"),
        });
        var application = await ApproveAsync(minsk, productId, Application(petrova.Id, [rav4], "BYN", 48, 20, ScheduleType.Annuity), ct);
        var contract = await ConcludeAsync(minsk, application, ct);
        log.WriteLine($"  {contract.Number} (Петрова М. С., Toyota RAV4)");
        await PayAsync(accountant, contract, 19_000m, "BYN", "Петрова Мария Сергеевна", null, ct);

        var kodiaq = Item(car, 32_000, dealer.Id, new JsonObject
        {
            ["vin"] = "TMBJJ7NS5M8012345",
            ["year"] = today.Year - 5,
            ["used"] = true,
            ["mileage"] = 85_000,
            ["car_brand"] = "skoda",
            ["car_model"] = "skoda_kodiaq",
            ["fuel"] = "diesel",
            ["engine_volume"] = 2.0m,
            ["power_hp"] = 150,
        });
        await CreateAsync(minsk, productId, Application(kuznetsov.Id, [kodiaq], "EUR", 36, 25, ScheduleType.Annuity), submit: true, ct);

        // Saved as a draft: the check shows the rules it breaks (mileage, currency for an individual).
        var id4 = Item(car, 28_000, dealer.Id, new JsonObject
        {
            ["vin"] = "WVGZZZE2ZNP054321",
            ["year"] = today.Year - 4,
            ["used"] = true,
            ["mileage"] = 180_000,
            ["car_brand"] = "volkswagen",
            ["car_model"] = "vw_id4",
            ["fuel"] = "electric",
            ["battery_kwh"] = 52m,
            ["power_hp"] = 204,
        });
        await CreateAsync(minsk, productId, Application(smirnov.Id, [id4], "EUR", 36, 20, ScheduleType.Annuity), submit: false, ct);
    }

    private async Task SeedTruckClientsAsync(
        HttpClient minsk, HttpClient officer, HttpClient accountant, long productId, AssetKind truck, CancellationToken ct)
    {
        log.WriteLine("Грузовой транспорт (Минск-1): договор на два тягача в евро с сезонным графиком.");
        var dealer = await PartyAsync(minsk, Organization("ООО «БелТракСервис»", "190000088", "Морозов М. М.", PartyRoleKind.Partner, PartnerKind.Supplier,
            street: "ул. Промышленная, 12"), ct);
        var logistics = await PartyAsync(minsk, Organization("ООО «Транзит Логистик»", "190000099", "Волков В. В.", PartyRoleKind.Client,
            street: "пр. Партизанский, 80"), ct);
        await ApproveComplianceAsync(officer, [logistics], ct);

        var maz = Item(truck, 78_000, dealer.Id, new JsonObject
        {
            ["vin"] = "Y3M5440B0R0001234",
            ["year"] = today.Year - 3,
            ["used"] = false,
            ["truck_brand"] = "maz",
            ["payload"] = 20m,
            ["axles"] = 2,
            ["refrigerator"] = false,
        });
        var volvo = Item(truck, 110_000, dealer.Id, new JsonObject
        {
            ["vin"] = "YV2RT40A5PB765432",
            ["year"] = today.Year - 4,
            ["used"] = true,
            ["mileage"] = 240_000,
            ["truck_brand"] = "volvo",
            ["payload"] = 18m,
            ["axles"] = 3,
            ["refrigerator"] = true,
            ["fridge_temp"] = -18,
        });
        var application = await ApproveAsync(minsk, productId, Application(logistics.Id, [maz, volvo], "EUR", 48, 20, ScheduleType.Seasonal), ct);
        var contract = await ConcludeAsync(minsk, application, ct);
        log.WriteLine($"  {contract.Number} (ООО «Транзит Логистик», МАЗ и Volvo)");
        await PayAsync(accountant, contract, 37_600m, "EUR", "ООО «Транзит Логистик»", "190000099", ct);
    }

    private async Task SeedEquipmentClientsAsync(
        HttpClient minsk, HttpClient gomel, HttpClient officer, HttpClient accountant, long productId, AssetKind equipment, CancellationToken ct)
    {
        log.WriteLine("Оборудование: договор в Гомель-1, одобренное заявление с агентом в Минск-1, черновик ИП с нарушенным правилом.");
        var medSupplier = await PartyAsync(gomel, Organization("ООО «Промоборудование»", "490000055", "Зайцев З. З.", PartyRoleKind.Partner, PartnerKind.Supplier,
            city: "Гомель", street: "ул. Советская, 20"), ct);
        var clinic = await PartyAsync(gomel, Organization("ООО «Медтехника Гомель»", "490000066", "Лебедева Л. Л.", PartyRoleKind.Client,
            city: "Гомель", street: "ул. Интернациональная, 7"), ct);
        var lebedev = await PartyAsync(gomel, Person("Лебедев", "Сергей", "Николаевич", "HB5678904", unp: "490000077"), ct);
        var print = await PartyAsync(minsk, Organization("ООО «Бета Принт»", "190000111", "Орлов О. О.", PartyRoleKind.Client, street: "ул. Типографская, 3"), ct);
        await ApproveComplianceAsync(officer, [clinic, print], ct);

        var ultrasound = Item(equipment, 240_000, medSupplier.Id, new JsonObject
        {
            ["equipment_class"] = "medical",
            ["manufacturer"] = "Mindray",
            ["serial_number"] = "DC70-0012",
            ["used"] = false,
            ["manufactured"] = Date(today.AddMonths(-6)),
        });
        var application = await ApproveAsync(gomel, productId,
            Application(clinic.Id, [ultrasound], "BYN", 36, 10, ScheduleType.Differentiated, extra: new JsonObject { ["region"] = "gomel", ["staff_count"] = 45 }), ct);
        var contract = await ConcludeAsync(gomel, application, ct);
        log.WriteLine($"  {contract.Number} (ООО «Медтехника Гомель», УЗИ-аппарат)");
        await PayAsync(accountant, contract, 24_000m, "BYN", "ООО «Медтехника Гомель»", "490000066", ct);

        var press = Item(equipment, 180_000, null, new JsonObject
        {
            ["equipment_class"] = "printing",
            ["manufacturer"] = "Heidelberg",
            ["serial_number"] = "SM52-4471",
            ["used"] = true,
            ["operating_hours"] = 12_000,
            ["manufactured"] = Date(today.AddYears(-4)),
        });
        await ApproveAsync(minsk, productId, Application(print.Id, [press], "BYN", 48, 25, ScheduleType.Annuity,
            [new(ParticipantRole.Agent, AgentPartnerId)], new JsonObject { ["region"] = "minsk", ["staff_count"] = 28 }), ct);

        var dental = Item(equipment, 45_000, medSupplier.Id, new JsonObject
        {
            ["equipment_class"] = "medical",
            ["manufacturer"] = "Sirona",
            ["serial_number"] = "C8-2291",
            ["used"] = false,
            ["manufactured"] = Date(today.AddMonths(-2)),
        });
        await CreateAsync(gomel, productId, Application(lebedev.Id, [dental], "BYN", 24, 10, ScheduleType.Annuity, extra: new JsonObject { ["region"] = "gomel" }),
            submit: false, ct);
    }

    private async Task DictionaryAsync(HttpClient admin, string code, string name, bool hierarchical, IReadOnlyList<Entry> entries, CancellationToken ct)
    {
        if ((await admin.GetAsync($"/api/dictionaries/{code}", ct)).StatusCode != HttpStatusCode.NotFound)
        {
            return;
        }

        await SendAsync(admin.PostAsJsonAsync("/api/dictionaries", new CreateDictionaryRequest(code, name, hierarchical), Json, ct), ct);
        var ids = new Dictionary<string, long>(StringComparer.Ordinal);
        var order = 1;
        foreach (var entry in entries)
        {
            var parentId = entry.Parent is null ? (long?)null : ids[entry.Parent];
            var created = await ReadAsync<EntryDto>(await admin.PostAsJsonAsync($"/api/dictionaries/{code}/entries",
                new CreateEntryRequest(entry.Code, entry.Name, order++, Opened, null, parentId, entry.Value), Json, ct), ct);
            ids[entry.Code] = created.Id;
        }
    }

    /// <summary>
    /// Design R4: the brands of trucks carry their country, a field that takes its value from «Страны», and some more
    /// brands with synonyms to find them by. Added once: a dictionary that already has fields is left as it is.
    /// </summary>
    private async Task BrandCountriesAsync(HttpClient admin, CancellationToken ct)
    {
        var brands = await GetAsync<DictionaryDto>(admin, "/api/dictionaries/truck_brands", ct);
        if (brands.Fields.Count > 0)
        {
            return;
        }

        var field = new DictionaryFieldInput(null, "Страна", DictionaryFieldType.Dictionary, "countries", false);
        var saved = await ReadAsync<DictionaryDto>(
            await admin.PutAsJsonAsync("/api/dictionaries/truck_brands", new UpdateDictionaryRequest(brands.Name, brands.Description, [field]), Json, ct), ct);
        var key = saved.Fields[0].Key;
        var entries = await GetAsync<List<EntryDto>>(admin, "/api/dictionaries/truck_brands/entries", ct);
        (string Code, string Name, string Country, string? Synonyms)[] wanted =
        [
            ("maz", "МАЗ", "BY", "MAZ"), ("volvo", "Volvo", "SE", null), ("man", "MAN", "DE", null), ("scania", "Scania", "SE", null),
            ("belaz", "БЕЛАЗ", "BY", "BelAZ"), ("amkodor", "Амкодор", "BY", "Amkodor"), ("shacman", "Shacman", "CN", "Шакман, Shaanxi"),
            ("kamaz", "КАМАЗ", "RU", "KAMAZ"),
        ];
        var order = entries.Select(e => e.SortOrder).DefaultIfEmpty(0).Max();
        foreach (var (code, name, country, synonyms) in wanted)
        {
            var attributes = new Dictionary<string, string?> { [key] = country };
            if (entries.FirstOrDefault(e => e.Code == code) is { } entry)
            {
                await SendAsync(admin.PutAsJsonAsync($"/api/dictionaries/truck_brands/entries/{entry.Id}",
                    new UpdateEntryRequest(entry.Name, entry.SortOrder, entry.Value, attributes, synonyms), Json, ct), ct);
            }
            else
            {
                await SendAsync(admin.PostAsJsonAsync("/api/dictionaries/truck_brands/entries",
                    new CreateEntryRequest(code, name, ++order, Opened, null, null, null, attributes, synonyms), Json, ct), ct);
            }
        }

        // A brand that is no longer offered stays for the contracts that hold it.
        if ((await GetAsync<List<EntryDto>>(admin, "/api/dictionaries/truck_brands/entries", ct)).FirstOrDefault(e => e.Code == "kamaz") is { ValidTo: null } kamaz)
        {
            await SendAsync(admin.PostAsJsonAsync($"/api/dictionaries/truck_brands/entries/{kamaz.Id}/close", new CloseEntryRequest(today), Json, ct), ct);
        }
    }

    /// <summary>The asset type with its published schema; created and published when the stand does not have it.</summary>
    private static async Task<AssetKind> AssetTypeAsync(
        HttpClient admin, string code, string name, long? parentId, IReadOnlyList<DraftItemRequest> items, CancellationToken ct,
        AssetOperationsConfiguration? operations = null)
    {
        var type = (await GetAsync<List<AssetTypeDto>>(admin, "/api/asset-types", ct)).FirstOrDefault(t => t.Code == code)
            ?? await ReadAsync<AssetTypeDto>(await admin.PostAsJsonAsync("/api/asset-types", new CreateAssetTypeRequest(code, name, parentId), Json, ct), ct);
        if (type.PublishedVersionId is { } published)
        {
            return new AssetKind(type.Id, published);
        }

        await SendAsync(admin.PutAsJsonAsync($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest(items, operations), Json, ct), ct);
        var schema = await ReadAsync<SchemaVersionDto>(await admin.PostAsJsonAsync($"/api/asset-types/{type.Id}/draft/publish", new { }, Json, ct), ct);
        return new AssetKind(type.Id, schema.Id);
    }

    private static LeaseItem Item(AssetKind kind, decimal cost, long? supplierId, JsonObject values) => new(kind.TypeId, kind.SchemaVersionId, cost, supplierId, values);

    private static ApplicationDocument Application(
        long clientId, IReadOnlyList<LeaseItem> items, string currency, int term, decimal advance, ScheduleType schedule,
        IReadOnlyList<Participant>? participants = null, JsonObject? extra = null) => new(
        new ClientRef(clientId), items, new LeaseTerms(currency, term, advance, schedule, 15), participants ?? [], [], extra);

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
