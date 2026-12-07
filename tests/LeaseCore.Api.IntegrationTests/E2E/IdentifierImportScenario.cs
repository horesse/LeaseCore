using System.Text.Json.Nodes;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

public sealed class IdentifierImportScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Selected_items_can_receive_identifiers_from_text_and_from_an_excel_column()
    {
        const string firstVin = "0000000000DEMX101";
        const string secondVin = "0000000000DEMX102";
        const string otherVin = "0000000000DEMX103";
        var catalog = await ApplicationCatalog.ArrangeAsync(api, withVin: true, withEquipment: true);
        var document = catalog.Document();
        var thirdValues = (JsonObject)document.ItemList[0].Characteristics!.DeepClone();
        thirdValues[catalog.Vin!] = otherVin;
        var third = document.ItemList[0] with { Characteristics = thirdValues };
        var equipment = catalog.Equipment!;
        var machine = new LeaseItem(equipment.TypeId, equipment.SchemaVersionId, 20_000, catalog.SupplierId,
            new JsonObject { [equipment.Serial] = 9001 });
        var otherMachine = machine with { Characteristics = new JsonObject { [equipment.Serial] = 9002 } };
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var application = await manager.PostJson("/api/applications",
            new CreateApplicationRequest(catalog.ProductId, document with { Items = [.. document.ItemList, third, machine, otherMachine] })).Read<ApplicationDto>();
        var path = $"/applications/{application.Id}";
        var page = await browser.SignInAsync(api, "minsk1.manager");
        await page.GotoAsync(path);
        await page.GetByRole(AriaRole.Button, new() { Name = "Предметы" }).ClickAsync();
        var groups = page.GetByRole(AriaRole.Group, new() { Name = "Виды имущества" });
        var items = page.GetByRole(AriaRole.Table, new() { Name = "Список предметов лизинга" });
        await Expect(items.GetByRole(AriaRole.Columnheader, new() { Name = "VIN" })).ToBeVisibleAsync();
        await Expect(items.GetByRole(AriaRole.Columnheader, new() { Name = "Заводской номер" })).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Checkbox, new() { Name = "Выбрать предмет 2", Exact = true }).CheckAsync();
        await page.GetByRole(AriaRole.Checkbox, new() { Name = "Выбрать предмет 1", Exact = true }).CheckAsync();
        var openImport = page.GetByRole(AriaRole.Button, new() { Name = "Вставить VIN", Exact = true });
        await openImport.ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Вставить VIN" });
        var apply = dialog.GetByRole(AriaRole.Button, new() { Name = "Заполнить столбец" });
        var text = dialog.GetByLabel("Значения столбца");
        await text.FillAsync($"VIN-TEXT-1\r\n{otherVin}");
        await Expect(dialog.GetByRole(AriaRole.Alert)).ToContainTextAsync("повторяющиеся значения");
        await Expect(apply).ToBeDisabledAsync();
        await text.FillAsync("VIN-TEXT-1\r\nVIN-TEXT-2");
        await PasswordResetScenario.ScreenshotAsync(page, "identifier-import-text.png");
        await apply.ClickAsync();
        await Expect(items).ToContainTextAsync("VIN-TEXT-2");

        await openImport.ClickAsync();
        await dialog.GetByText("Из Excel", new() { Exact = true }).ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Radio, new() { Name = "Из Excel" })).ToBeCheckedAsync();
        var response = await page.RunAndWaitForResponseAsync(() => dialog.GetByLabel("Файл Excel").SetInputFilesAsync(new FilePayload
        {
            Name = "Автопарк.xlsx",
            MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            Buffer = Workbook(firstVin, secondVin),
        }), response => response.Url.EndsWith("/identifier-import-preview", StringComparison.Ordinal));
        Assert.True(response.Ok, await response.TextAsync());
        var preview = dialog.GetByRole(AriaRole.Table, new() { Name = "Предпросмотр заполнения" });
        var rows = preview.GetByRole(AriaRole.Row);
        await Expect(rows.Nth(1).GetByRole(AriaRole.Rowheader)).ToHaveTextAsync("1");
        await Expect(rows.Nth(1).GetByRole(AriaRole.Cell)).ToHaveTextAsync(["B4", firstVin]);
        await Expect(rows.Nth(2).GetByRole(AriaRole.Rowheader)).ToHaveTextAsync("2");
        await Expect(rows.Nth(2).GetByRole(AriaRole.Cell)).ToHaveTextAsync(["B6", secondVin]);
        var excelColumn = dialog.GetByLabel("Столбец Excel");
        await excelColumn.ChooseAsync("C");
        await Expect(dialog.GetByRole(AriaRole.Alert)).ToContainTextAsync("Сохраните VIN в Excel как текст");
        await Expect(apply).ToBeDisabledAsync();
        await excelColumn.ChooseAsync("B");
        await PasswordResetScenario.ScreenshotAsync(page, "identifier-import-excel.png");

        var before = await manager.GetJson<ApplicationDto>($"/api{path}");
        Assert.Equal(application.Version, before.Version);
        Assert.Empty(before.Files);
        await apply.ClickAsync();
        await Expect(items).ToContainTextAsync(secondVin);
        await groups.GetByRole(AriaRole.Button, new() { Name = "Оборудование" }).ClickAsync();
        await Expect(items).ToContainTextAsync("9001");
        await Expect(items.GetByRole(AriaRole.Columnheader, new() { Name = "VIN" })).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Вставить VIN", Exact = true })).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Checkbox, new() { Name = "Выбрать все видимые предметы" }).CheckAsync();
        await Expect(items.GetByRole(AriaRole.Checkbox, new() { Name = "Выбрать предмет 4", Exact = true })).ToBeCheckedAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Вставить Заводской номер", Exact = true }).ClickAsync();
        var serialDialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Вставить Заводской номер" });
        await serialDialog.GetByLabel("Значения столбца").FillAsync("1234\n5.678");
        await Expect(serialDialog.GetByRole(AriaRole.Alert)).ToContainTextAsync("Введите целое число");
        await serialDialog.GetByText("Из Excel", new() { Exact = true }).ClickAsync();
        await serialDialog.GetByLabel("Файл Excel").SetInputFilesAsync(new FilePayload
        {
            Name = "Оборудование.xlsx",
            MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            Buffer = Workbook(firstVin, secondVin),
        });
        await Expect(serialDialog.GetByText("Оборудование", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(serialDialog.GetByRole(AriaRole.Table).GetByRole(AriaRole.Row).Nth(2).GetByRole(AriaRole.Cell))
            .ToHaveTextAsync(["A3", "5678"]);
        await PasswordResetScenario.ScreenshotAsync(page, "identifier-import-equipment.png");
        await serialDialog.GetByRole(AriaRole.Button, new() { Name = "Заполнить столбец" }).ClickAsync();
        await Expect(items).ToContainTextAsync("5678");
        await page.GetByRole(AriaRole.Button, new() { Name = "Открыть предмет 4", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "К списку предметов" }).ClickAsync();
        await Expect(items).ToContainTextAsync("1234");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить", Exact = true }).ClickAsync();
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("Сохранено");
        var saved = await manager.GetJson<ApplicationDto>($"/api{path}");
        Assert.Equal([firstVin, secondVin, otherVin],
            saved.Document.ItemList.Where(i => i.AssetTypeId == catalog.TypeId).Select(i => i.Characteristics![catalog.Vin!]?.GetValue<string>()));
        Assert.Equal([1234, 5678], saved.Document.ItemList.Skip(3).Select(i => i.Characteristics![equipment.Serial]!.GetValue<int>()));
        Assert.Empty(saved.Files);

        await catalog.ApproveClientAsync(api);
        await manager.PostJson($"/api{path}/submit", new StatusActionRequest(null)).Read<ApplicationDto>();
        using var reviewer = await api.CreateClientAsync("minsk.region.head");
        await reviewer.PostJson($"/api{path}/approve", new StatusActionRequest(null)).Read<ApplicationDto>();
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        await page.GotoAsync($"/contracts/{contract.Id}?tab=items");
        var contractItems = page.GetByRole(AriaRole.Table, new() { Name = "Предметы лизинга" });
        await Expect(contractItems.GetByRole(AriaRole.Columnheader, new() { Name = "VIN" })).ToBeVisibleAsync();
        await groups.GetByRole(AriaRole.Button, new() { Name = "Оборудование" }).ClickAsync();
        await Expect(contractItems.GetByRole(AriaRole.Cell, new() { Name = "5678", Exact = true })).ToBeVisibleAsync();
        await Expect(contractItems.GetByRole(AriaRole.Columnheader, new() { Name = "VIN" })).ToHaveCountAsync(0);
        await PasswordResetScenario.ScreenshotAsync(page, "identifier-contract-equipment.png");
    }

    private static byte[] Workbook(string firstVin, string secondVin)
    {
        using var stream = new MemoryStream();
        using (var file = SpreadsheetDocument.Create(stream, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
        {
            var book = file.AddWorkbookPart();
            var sheets = new Sheets();
            book.Workbook = new Workbook(sheets);
            AddSheet("Сводка", 1, new Row(TextCell("A1", "Партия автомобилей")) { RowIndex = 1U });
            AddSheet("Автопарк", 2,
                new Row(TextCell("A2", "Модель"), TextCell("B2", "VIN"), TextCell("C2", "Номер")) { RowIndex = 2U },
                new Row(TextCell("A4", "Golf"), TextCell("B4", firstVin), new Cell(new CellValue("1234")) { CellReference = "C4" }) { RowIndex = 4U },
                new Row(TextCell("A6", "Golf"), TextCell("B6", secondVin), new Cell(new CellValue("5678")) { CellReference = "C6" }) { RowIndex = 6U });
            AddSheet("Оборудование", 3,
                new Row(TextCell("A1", "Заводской номер")) { RowIndex = 1U },
                new Row(new Cell(new CellValue("1234")) { CellReference = "A2" }) { RowIndex = 2U },
                new Row(new Cell(new CellValue("5678")) { CellReference = "A3" }) { RowIndex = 3U });
            book.Workbook.Save();

            void AddSheet(string name, uint id, params Row[] rows)
            {
                var part = book.AddNewPart<WorksheetPart>();
                part.Worksheet = new Worksheet(new SheetData(rows));
                sheets.Append(new Sheet { Name = name, SheetId = id, Id = book.GetIdOfPart(part) });
            }
        }

        return stream.ToArray();
    }

    private static Cell TextCell(string address, string value) =>
        new(new InlineString(new Text(value))) { CellReference = address, DataType = CellValues.InlineString };
}
