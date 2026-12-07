using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Contracts.Printing;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Credit;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using ApplicationPage = LeaseCore.Origination.Endpoints.PagedResult<LeaseCore.Origination.Endpoints.ApplicationListItem>;
using ContractPage = LeaseCore.Contracts.Endpoints.PagedResult<LeaseCore.Contracts.Endpoints.ContractListItem>;

namespace LeaseCore.DemoSeed;

public sealed partial class DemoSeeder
{
    public const string OperationsProductCode = "demo_operations";
    private const string OperationsProductName = "Лизинговые операции (демо)";
    private const string DemoScenarioField = "demo_leasing_scenario";

    private async Task<bool> SeedLeasingOperationsAsync(HttpClient admin, CancellationToken ct)
    {
        using var owner = await login("product.owner");
        using var manager = await login("minsk1.manager");
        using var reviewer = await login("minsk.region.head");
        using var officer = await login("compliance");
        using var accountant = await login("accountant");
        return await new OperationsSeed(this, admin, owner, manager, reviewer, officer, accountant, today, log).RunAsync(ct);
    }

    private sealed partial class OperationsSeed(
        DemoSeeder seed, HttpClient admin, HttpClient owner, HttpClient manager, HttpClient reviewer, HttpClient officer,
        HttpClient accountant, DateOnly today, TextWriter log)
    {
        private bool _changed;

        public async Task<bool> RunAsync(CancellationToken ct)
        {
            var types = await GetAsync<List<AssetTypeDto>>(admin, "/api/asset-types", ct);
            var car = PublishedAsset(types, "car");
            var equipment = PublishedAsset(types, "equipment");
            var product = await ProductAsync(car, equipment, ct);
            await EnsureCreditRouteAsync(product.Id, ct);

            var carrier = await EnsurePartyAsync(Organization("ООО «Демо СеверТранс»", "199000201", "Северин А. И.", PartyRoleKind.Client), ct);
            var supplier = await EnsurePartyAsync(Organization("ООО «Демо Автопоставка»", "199000202", "Ветров И. А.", PartyRoleKind.Partner, PartnerKind.Supplier), ct);
            var workshop = await EnsurePartyAsync(Organization("ООО «Демо ТехноЛиния»", "199000203", "Линов М. С.", PartyRoleKind.Client), ct);
            var applicant = await EnsurePartyAsync(Organization("ООО «Демо Новый Цех»", "199000204", "Егоров П. И.", PartyRoleKind.Client), ct);
            await EnsureComplianceAsync([carrier, workshop, applicant], ct);

            var active = await ApplicationAsync(product.Id, "Валютная оговорка и передача автомобиля",
                Application(carrier.Id, [DemoCar(car, supplier.Id, "TMB0000000DEM0201", 44_800) with
                {
                    ManufacturerSubsidy = 4_800,
                    SubsidyBasis = "Программа производителя «Демо-2026»",
                }], "EUR", 36, 20, ScheduleType.Annuity) with
                {
                    Terms = new("EUR", 36, 20, ScheduleType.Annuity, 15, BynSettlement: true, MonthlyInsurancePremium: 62.50m),
                }, ct);
            var pending = await ApplicationAsync(product.Id, "Поставка с частичной оплатой",
                Application(carrier.Id, [DemoCar(car, supplier.Id, "TMB0000000DEM0202", 36_500)], "EUR", 36, 25, ScheduleType.Differentiated), ct);
            var activeContract = await ContractAsync(await SubmitAndApproveAsync(active, ct), ct);
            var supplyContract = await ContractAsync(await SubmitAndApproveAsync(pending, ct), ct);
            await SeedCarOperationsAsync(activeContract, supplyContract, supplier.DisplayName, ct);
            await SeedAgreementAsync(activeContract, ct);
            await SeedStatementAsync(carrier, activeContract, supplyContract, ct);
            await SeedSignedAgreementAsync(supplyContract, ct);

            var returnItems = new[] { DemoMachine(equipment, "DEMO-TL-01", 37_000), DemoMachine(equipment, "DEMO-TL-02", 29_000) };
            var leaseback = await ApplicationAsync(product.Id, "Возвратный лизинг с залогом и решением комитета",
                Application(workshop.Id, returnItems, "BYN", 24, 20, ScheduleType.Differentiated,
                    [new(ParticipantRole.Guarantor, carrier.Id)]), ct);
            leaseback = await EnsureLeasebackFilesAsync(leaseback, ct);
            leaseback = await SubmitAsync(leaseback, ct);
            await SeedCreditAsync(leaseback, resolve: true, ct);
            leaseback = await GetAsync<ApplicationDto>(manager, $"/api/applications/{leaseback.Id}", ct);
            var returned = await ContractAsync(leaseback, ct);
            await SeedReturnOperationsAsync(returned, ct);

            var inReview = await ApplicationAsync(product.Id, "Заочное голосование по новой линии",
                Application(applicant.Id, [DemoMachine(equipment, "DEMO-NC-01", 98_000)], "BYN", 48, 15, ScheduleType.Annuity), ct);
            await SeedCreditAsync(await SubmitAsync(inReview, ct), resolve: false, ct);

            await SeedFleetAsync(car, equipment, supplier, ct);
            await SeedRealEstateAsync(ct);

            if (_changed)
            {
                log.WriteLine($"Лизинговые операции: {activeContract.Number} — валютная оговорка, полис и осмотр. {supplyContract.Number} — поставка. {returned.Number} — возвратный лизинг, склад и продажа.");
                log.WriteLine($"Кредитный комитет: заявление {inReview.Number} открыто для заочного голосования.");
            }
            return _changed;
        }

        private static AssetKind PublishedAsset(IReadOnlyList<AssetTypeDto> types, string code)
        {
            var type = types.Single(t => t.Code == code);
            return new(type.Id, type.PublishedVersionId ?? throw new InvalidOperationException($"Нет опубликованной схемы вида имущества {code}."));
        }

        private async Task<ProductDto> ProductAsync(AssetKind car, AssetKind equipment, CancellationToken ct)
        {
            var product = (await GetAsync<List<ProductDto>>(owner, "/api/products", ct)).SingleOrDefault(p => p.Code == OperationsProductCode);
            if (product?.ActiveVersionId is not null)
            {
                return product;
            }

            product ??= await PostAsync<ProductDto>(owner, "/api/products", new CreateProductRequest(OperationsProductCode, OperationsProductName), ct);
            var form = await ScenarioFormAsync(ct);
            var terms = new ProductTerms
            {
                AssetTypeIds = [car.TypeId, equipment.TypeId],
                ClientTypes = [ClientType.Organization],
                Currencies = ["EUR", "BYN"],
                ScheduleTypes = [ScheduleType.Annuity, ScheduleType.Differentiated],
                AdvancePercent = new NumberRange(10, 50),
                Rate = Pricing.Fixed(12),
                Advance = Pricing.Fixed(10),
                BuyoutPercent = 1,
                VatPercent = 20,
                PenaltyRatePerDay = 0.1m,
                ContractNumberMask = "OPS-{ГГГГ}-{СЧЁТЧИК:5}",
            };
            await SendAsync(owner.PutAsJsonAsync($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms, form, []), Json, ct), ct);
            await UploadTemplateAsync(owner, product.Id, "Лизинговые операции. Демо-договор", [], ct);
            await PostAsync<ProductVersionDto>(owner, $"/api/products/{product.Id}/draft/publish", new PublishProductRequest(Opened, null), ct);
            return product;
        }

        private async Task<ApplicationForm> ScenarioFormAsync(CancellationToken ct)
        {
            var scenario = await seed.CharacteristicAsync(admin, new SaveCharacteristicRequest(
                DemoScenarioField, "Демонстрационный сценарий", CharacteristicType.String, null, null, null, false,
                new CharacteristicRules { MaxLength = 100 }), ct);
            var form = new ApplicationForm();
            return form with
            {
                Sections = form.Sections.Select(section => section.Section == FormSection.Extra ? section with { Enabled = true } : section).ToList(),
                ExtraFields = [new(scenario.Id, scenario.Code, 1, true, "Демонстрация")],
            };
        }

        private async Task EnsureCreditRouteAsync(long productId, CancellationToken ct)
        {
            var routes = await GetAsync<List<CreditRoute>>(admin, $"/api/credit/routes?productId={productId}", ct);
            if (!routes.Any(r => r.Currency == "BYN"))
            {
                await PostAsync<CreditRoute>(admin, "/api/credit/routes", new CreditRouteRequest(productId, today, "BYN", 25_000, 250_000, 60, 2), ct);
            }
        }

        private async Task<PartyDto> EnsurePartyAsync(SavePartyRequest request, CancellationToken ct)
        {
            var parties = await GetAsync<PartyPage>(manager, $"/api/parties?search={request.Unp}", ct);
            var found = parties.Items.SingleOrDefault(p => p.Unp == request.Unp);
            if (found is null)
            {
                return await PostAsync<PartyDto>(manager, "/api/parties", request, ct);
            }

            if (request.Roles!.Any(role => !found.Roles.Contains(role)))
            {
                throw new InvalidOperationException($"Лицо с УНП {request.Unp} не имеет роли, нужной для демонстрационного сценария.");
            }

            return await GetAsync<PartyDto>(manager, $"/api/parties/{found.Id}", ct);
        }

        private async Task EnsureComplianceAsync(IEnumerable<PartyDto> clients, CancellationToken ct)
        {
            foreach (var client in clients.Where(c => c.Compliance == ComplianceStatus.NotChecked))
            {
                await ApproveComplianceAsync(officer, [client], ct);
                _changed = true;
            }
        }

        private async Task<ApplicationDto> ApplicationAsync(long productId, string scenario, ApplicationDocument document, CancellationToken ct)
        {
            var candidates = await GetAsync<ApplicationPage>(manager, $"/api/applications?clientId={document.Client!.PartyId}&productId={productId}&pageSize=200", ct);
            foreach (var candidate in candidates.Items)
            {
                var existing = await GetAsync<ApplicationDto>(manager, $"/api/applications/{candidate.Id}", ct);
                if (existing.Document.Extra?[DemoScenarioField]?.GetValue<string>() == scenario)
                {
                    return existing;
                }
            }

            var created = await CreateAsync(manager, productId, document with { Extra = new JsonObject { [DemoScenarioField] = scenario } }, submit: false, ct);
            _changed = true;
            return created;
        }

        private async Task<ApplicationDto> SubmitAsync(ApplicationDto application, CancellationToken ct) =>
            application.Actions.Contains(ApplicationAction.Submit)
                ? await PostAsync<ApplicationDto>(manager, $"/api/applications/{application.Id}/submit", new StatusActionRequest(null), ct)
                : application;

        private async Task<ApplicationDto> SubmitAndApproveAsync(ApplicationDto application, CancellationToken ct)
        {
            application = await SubmitAsync(application, ct);
            var path = $"/api/applications/{application.Id}";
            var approval = await GetAsync<ApplicationDto>(reviewer, path, ct);
            return approval.Actions.Contains(ApplicationAction.Approve)
                ? await PostAsync<ApplicationDto>(reviewer, $"{path}/approve", new StatusActionRequest("Одобрено для демонстрации"), ct)
                : approval;
        }

        private async Task<ContractDto> ContractAsync(ApplicationDto application, CancellationToken ct)
        {
            var contracts = await GetAsync<ContractPage>(manager, $"/api/contracts?applicationId={application.Id}", ct);
            if (contracts.Items.SingleOrDefault() is { } existing)
            {
                return await GetAsync<ContractDto>(manager, $"/api/contracts/{existing.Id}", ct);
            }

            var contract = await seed.ConcludeAsync(manager, application, ct);
            _changed = true;
            return contract;
        }

        private async Task<T> PostAsync<T>(HttpClient client, string path, object body, CancellationToken ct)
        {
            var result = await ReadAsync<T>(await client.PostAsJsonAsync(path, body, Json, ct), ct);
            _changed = true;
            return result;
        }

        private async Task<ApplicationDto> EnsureLeasebackFilesAsync(ApplicationDto application, CancellationToken ct)
        {
            if (application.Status != ApplicationStatus.Draft || application.Document.Leaseback is not null)
            {
                return application;
            }

            var path = $"/api/applications/{application.Id}";
            var proof = new[]
            {
                ("Демо — право собственности.docx", "Предметы DEMO-TL-01 и DEMO-TL-02 числятся на балансе демонстрационного продавца."),
                ("Демо — сведения об обременении.docx", "По условиям учебного примера на предметах DEMO-TL-01 и DEMO-TL-02 обременений нет."),
                ("Демо — согласие на продажу.docx", "Для учебного примера участники согласовали продажу двух станков с последующим возвратным лизингом."),
                ("Демо — обеспечение.docx", "Дополнительное оборудование DEMO-LIEN-01 принято в залог по условиям учебного примера."),
            };
            var files = new List<FileLink>();
            foreach (var (name, paragraph) in proof)
            {
                var existing = application.Files.FirstOrDefault(file => file.Name == name);
                if (existing is null)
                {
                    using var form = new MultipartFormDataContent();
                    var content = new ByteArrayContent(ContractTemplate.Example(name, paragraph));
                    content.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.wordprocessingml.document");
                    form.Add(content, "file", name);
                    existing = await ReadAsync<ApplicationFileDto>(await manager.PostAsync($"{path}/files?internal=true", form, ct), ct);
                    _changed = true;
                }

                files.Add(new(existing.Id, existing.Name, existing.Internal));
            }

            var current = await GetAsync<ApplicationDto>(manager, path, ct);
            var valuations = current.Document.ItemList.Select((item, index) => new LeasebackValuation(
                index, $"ДЕМО-ОС-{index + 1:D2}", item.Cost - 4_000, item.Cost + 5_000,
                "ООО «Демо Оценка»", current.Date, LeasebackBasis.AgreedPrice, null)).ToList();
            var document = current.Document with
            {
                Files = [.. current.Document.FileList, .. files.Where(f => current.Document.FileList.All(l => l.FileId != f.FileId))],
                Leaseback = new(valuations, files[0].FileId, files[1].FileId, true, files[2].FileId),
                Collateral = [new("Вспомогательный компрессор", "DEMO-LIEN-01", 8_500, "BYN", files[3].FileId)],
            };
            return await PutVersionAsync<ApplicationDto>(path, new SaveApplicationRequest(document), current.Version, ct);
        }

        private async Task SeedCreditAsync(ApplicationDto application, bool resolve, CancellationToken ct)
        {
            if (application.Status != ApplicationStatus.UnderReview)
            {
                return;
            }

            var path = $"/api/credit/applications/{application.Id}";
            var dossier = await GetAsync<CreditDossier>(reviewer, path, ct);
            if (dossier.Assessment is null && dossier.CanAssess)
            {
                var assessment = resolve
                    ? new CreditAssessment(24_000, 21, 22, 23, 19, "Учебный сценарий. Оценка оборудования и документы обеспечения проверены.")
                    : new CreditAssessment(67_000, 17, 18, 19, 16, "Учебный сценарий. Запрошены уточнённый прогноз выручки и график запуска линии.");
                dossier = await PostAsync<CreditDossier>(reviewer, $"{path}/assessment", assessment, ct);
            }

            if (dossier.CanOpen && (dossier.Application.ClosesAt is null || resolve))
            {
                var deadline = new DateTimeOffset(today.AddDays(14).ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero);
                dossier = await PostAsync<CreditDossier>(reviewer, $"{path}/voting", new OpenCreditVoteRequest(deadline, 2, !resolve), ct);
            }

            if (dossier.Votes.Count == 0 && dossier.CanVote)
            {
                dossier = await PostAsync<CreditDossier>(reviewer, $"{path}/votes", resolve
                    ? new CreditVoteRequest(CreditVoteChoice.Approve, "Риск укладывается в лимиты. Документы проверены.", null)
                    : new CreditVoteRequest(CreditVoteChoice.Conditional, "Запуск линии зависит от поставки инструмента.", "Предоставить подтверждённый график запуска."), ct);
            }

            if (!resolve)
            {
                return;
            }

            dossier = await GetAsync<CreditDossier>(admin, path, ct);
            if (dossier.Votes.Count < 2 && dossier.CanVote)
            {
                dossier = await PostAsync<CreditDossier>(admin, $"{path}/votes", new CreditVoteRequest(
                    CreditVoteChoice.Approve, "Стоимость приобретения подтверждена независимой оценкой.", null), ct);
            }
            if (dossier.CanResolve)
            {
                await PostAsync<CreditDossier>(admin, $"{path}/resolution", new CreditResolutionRequest("ДЕМО-КК-01", false), ct);
            }
        }

        private async Task SeedAgreementAsync(ContractDto contract, CancellationToken ct)
        {
            var path = $"/api/contracts/{contract.Id}";
            var documents = await GetAsync<ContractDocumentsDto>(manager, $"{path}/documents", ct);
            if (documents.Printed.Count == 0 && documents.Available.Any(d => d.Type == DocumentType.Contract && d.Reason is null))
            {
                await PostAsync<PrintedDocumentDto>(manager, $"{path}/documents", new PrintDocumentRequest(DocumentType.Contract), ct);
            }
            if (!contract.Actions.Contains(ContractAction.Revise) || contract.Revisions.Count > 1)
            {
                return;
            }
            var draft = contract.Draft is null
                ? await PostAsync<DraftDto>(manager, $"{path}/draft", new OpenDraftRequest(RevisionKind.Restructuring), ct)
                : await GetAsync<DraftDto>(manager, $"{path}/draft", ct);
            const string firstBasis = "Демо. Сезонный сдвиг даты платежа";
            if (draft.Kind != RevisionKind.Restructuring || draft.Version > 2 || (draft.Basis is not null && draft.Basis != firstBasis))
            {
                return;
            }
            var terms = draft.Snapshot.Terms;
            var updated = TermsFor(draft, terms.TermMonths, paymentDay: 20);
            if (draft.Version == 1)
            {
                draft = await PutVersionAsync<DraftDto>($"{path}/draft",
                    new DraftInput(today, today.AddDays(7), firstBasis, updated), draft.Version, ct);
            }
            await PutVersionAsync<DraftDto>($"{path}/draft",
                new DraftInput(today, today.AddDays(7), "Демо. Согласован новый день платежа", updated with { PaymentDay = 25 }), draft.Version, ct);
        }

        private async Task SeedSignedAgreementAsync(ContractDto contract, CancellationToken ct)
        {
            if (!contract.Actions.Contains(ContractAction.Revise) || contract.Revisions.Count > 1)
            {
                return;
            }

            var path = $"/api/contracts/{contract.Id}/draft";
            const string basis = "Демо. Уточнён срок графика после частичной оплаты";
            var draft = contract.Draft is null
                ? await PostAsync<DraftDto>(manager, path, new OpenDraftRequest(RevisionKind.Restructuring), ct)
                : await GetAsync<DraftDto>(manager, path, ct);
            if (draft.Kind != RevisionKind.Restructuring || (draft.Version > 1 && draft.Basis != basis))
            {
                return;
            }
            if (draft.Version == 1)
            {
                var terms = TermsFor(draft, draft.Snapshot.Terms.TermMonths + 6, paymentDay: 18);
                draft = await PutVersionAsync<DraftDto>(path, new DraftInput(today, contract.SignedOn, basis, terms), draft.Version, ct);
            }
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{path}/sign");
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft.Version}\""));
            await SendAsync(manager.SendAsync(request, ct), ct);
            _changed = true;
        }

        private static DraftTermsInput TermsFor(DraftDto draft, int months, int paymentDay)
        {
            var terms = draft.Snapshot.Terms;
            return new(months, terms.ScheduleType, paymentDay, terms.BuyoutPercent, terms.SeasonalCoefficients,
                draft.Snapshot.Items.Select(i => i.Rate.Value!.Value).ToList());
        }

        private async Task<T> PutVersionAsync<T>(string path, object body, int version, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body, options: Json) };
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
            var result = await ReadAsync<T>(await manager.SendAsync(request, ct), ct);
            _changed = true;
            return result;
        }

        private static LeaseItem DemoCar(AssetKind car, long supplierId, string vin, decimal price) =>
            Item(car, price, supplierId, new JsonObject
            {
                ["vin"] = vin, ["year"] = 2025, ["used"] = false,
                ["car_brand"] = "skoda", ["car_model"] = "skoda_octavia", ["fuel"] = "petrol",
                ["engine_volume"] = 1.4m, ["power_hp"] = 150,
            });

        private static LeaseItem DemoMachine(AssetKind kind, string serial, decimal price) =>
            Item(kind, price, null, new JsonObject
            {
                ["equipment_class"] = "metalworking", ["manufacturer"] = "Демо Станкопром", ["serial_number"] = serial,
                ["used"] = true, ["operating_hours"] = 2_900, ["manufactured"] = "2024-08-15",
            });
    }
}
