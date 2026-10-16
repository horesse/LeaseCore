using System.Net.Http.Json;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;

namespace LeaseCore.DemoSeed;

public sealed partial class DemoSeeder
{
    /// <summary>
    /// Design «Структура»: heads of the units, staff hired without an account (the administrator binds one later), a
    /// transfer with a new position and a former employee to hire again.
    /// </summary>
    private async Task SeedStaffAsync(HttpClient admin, CancellationToken ct)
    {
        log.WriteLine("Структура: руководители подразделений, сотрудники без учётных записей, перевод и уволенный.");
        var units = (await GetAsync<List<OrgUnitDto>>(admin, "/api/org-units", ct)).ToDictionary(u => u.Code);
        var staff = await GetAsync<List<EmployeeDto>>(admin, "/api/employees", ct);
        var numbers = staff.Select(e => int.TryParse(e.PersonnelNumber, out var n) ? n : 0).DefaultIfEmpty(0).Max();
        string Next() => $"{++numbers:D6}";

        async Task<EmployeeDto> HireAsync(
            string last, string first, string middle, string document, string position, string unit, DateOnly from, EmploymentContract contract,
            string order, string email, string phone, string extension, DateOnly? probation = null) =>
            await ReadAsync<EmployeeDto>(
                await admin.PostAsJsonAsync("/api/employees", new HireEmployeeRequest(
                    null, new PersonDto(last, first, middle, new DateOnly(1988, 5, 12), "passport", document), Next(), null, position, units[unit].Id, from,
                    null, contract, probation, order, email, phone, extension), Json, ct),
                ct);

        var director = await HireAsync(
            "Кузнецов", "Андрей", "Викторович", "MP2500118", "Директор филиала", "minsk1", today.AddYears(-3), EmploymentContract.FixedTerm,
            "№ 3-к от " + today.AddYears(-3).ToString("dd.MM.yyyy"), "a.kuznetsov@demo-leasing.by", "+375 17 200-00-10", "210");
        var specialist = await HireAsync(
            "Лебедева", "Мария", "Андреевна", "MP2500131", "Специалист", "minsk1", today.AddYears(-2), EmploymentContract.Labor,
            "№ 44-к от " + today.AddYears(-2).ToString("dd.MM.yyyy"), "m.lebedeva@demo-leasing.by", "+375 17 200-00-14", "214");
        await HireAsync(
            "Зайцева", "Зоя", "Захаровна", "MP2500142", "Менеджер по сделкам", "minsk1", today.AddMonths(-1), EmploymentContract.Labor,
            "№ 58-к от " + today.AddMonths(-1).ToString("dd.MM.yyyy"), "z.zaitseva@demo-leasing.by", "+375 17 200-00-22", "222", today.AddMonths(2));
        var gomelHead = await HireAsync(
            "Волкова", "Вера", "Петровна", "MP2500150", "Директор филиала", "gomel1", today.AddYears(-4), EmploymentContract.FixedTerm,
            "№ 7-к от " + today.AddYears(-4).ToString("dd.MM.yyyy"), "v.volkova@demo-leasing.by", "+375 232 20-00-10", "110");
        var former = await HireAsync(
            "Ковальчук", "Андрей", "Петрович", "MP2500160", "Менеджер по сделкам", "gomel1", today.AddYears(-2), EmploymentContract.Labor,
            "№ 12-к от " + today.AddYears(-2).ToString("dd.MM.yyyy"), "a.kovalchuk@demo-leasing.by", "+375 232 20-00-31", "131");

        await SendAsync(admin.PostAsJsonAsync($"/api/employees/{specialist.Id}/transfer", new TransferEmployeeRequest(
            units["minsk1_d3"].Id, today.AddMonths(-6), "Ведущий специалист", "№ 31-к от " + today.AddMonths(-6).ToString("dd.MM.yyyy")), Json, ct), ct);
        await SendAsync(admin.PostAsJsonAsync($"/api/employees/{former.Id}/dismiss", new DismissEmployeeRequest(today.AddMonths(-3)), Json, ct), ct);

        var heads = new Dictionary<string, long>
        {
            ["minsk1"] = director.Id,
            ["gomel1"] = gomelHead.Id,
        };
        foreach (var (code, account) in new[] { ("hq", "00000000-0000-4000-8000-000000000001"), ("minsk", "00000000-0000-4000-8000-000000000005") })
        {
            if (staff.FirstOrDefault(e => e.AccountSubject == account) is { } head)
            {
                heads[code] = head.Id;
            }
        }

        foreach (var (code, head) in heads)
        {
            var unit = units[code];
            await SendAsync(admin.PutAsJsonAsync($"/api/org-units/{unit.Id}", new UpdateOrgUnitRequest(unit.Name, unit.ValidFrom, unit.ValidTo, head), Json, ct), ct);
        }
    }
}
