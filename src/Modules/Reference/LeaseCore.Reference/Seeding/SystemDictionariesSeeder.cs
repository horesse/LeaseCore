using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Reference.Seeding;

/// <summary>REF-2: system dictionaries. Idempotent: adds only what is missing, never overwrites edits.</summary>
internal sealed class SystemDictionariesSeeder : IModuleSeeder
{
    private static readonly DateOnly Since = new(2000, 1, 1);

    public static readonly (string Code, string Name, bool Hierarchical, (string Code, string Name)[] Entries)[] Dictionaries =
    [
        ("currencies", "Валюты (ISO 4217)", false,
        [
            ("BYN", "Белорусский рубль"), ("EUR", "Евро"), ("USD", "Доллар США"),
            ("RUB", "Российский рубль"), ("CNY", "Китайский юань"), ("PLN", "Польский злотый"),
            ("GBP", "Фунт стерлингов"), ("CHF", "Швейцарский франк"), ("JPY", "Японская иена"), ("KZT", "Казахстанский тенге"),
            ("UAH", "Украинская гривна"), ("TRY", "Турецкая лира"), ("AED", "Дирхам ОАЭ"), ("CZK", "Чешская крона"), ("SEK", "Шведская крона"),
        ]),
        ("vat-rates", "Ставки НДС", false, [("20", "20%"), ("10", "10%"), ("0", "0%"), ("none", "Без НДС")]),
        ("insurers", "Страховщики", false, []),
        ("insurance-types", "Виды страхования", false,
        [("casco", "КАСКО"), ("liability", "Гражданская ответственность"), ("property", "Страхование имущества")]),
        ("registration-authorities", "Органы регистрации имущества", false,
        [("gai", "ГАИ"), ("gostekhnadzor", "Гостехнадзор")]),
        ("payment-kinds", "Виды платежей", false,
        [
            ("advance", "Аванс"), ("lease", "Лизинговый платёж"), ("buyout", "Выкупная стоимость"),
            ("penalty", "Пеня"), ("commission", "Комиссия"),
        ]),
        ("legal-forms", "Организационно-правовые формы", false,
        [
            ("ooo", "Общество с ограниченной ответственностью"), ("odo", "Общество с дополнительной ответственностью"),
            ("oao", "Открытое акционерное общество"), ("zao", "Закрытое акционерное общество"),
            ("chup", "Частное унитарное предприятие"), ("up", "Унитарное предприятие"),
        ]),
        ("countries", "Страны", false,
        [
            ("BY", "Беларусь"), ("RU", "Россия"), ("PL", "Польша"), ("LT", "Литва"), ("LV", "Латвия"),
            ("DE", "Германия"), ("CN", "Китай"), ("KZ", "Казахстан"), ("SE", "Швеция"), ("CZ", "Чехия"),
        ]),
        ("banks", "Банки", false,
        [
            ("AKBBBY2X", "ОАО «АСБ Беларусбанк»"), ("PJCBBY2X", "ОАО «Приорбанк»"), ("BAPBBY2X", "ОАО «Белагропромбанк»"),
            ("ALFABY2X", "ЗАО «Альфа-Банк»"), ("BELBBY2X", "ОАО «Банк развития»"), ("MTBKBY22", "ЗАО «МТБанк»"),
        ]),
        ("document-types", "Документы, удостоверяющие личность", false,
        [
            ("passport", "Паспорт гражданина РБ"), ("id-card", "ID-карта"), ("residence-permit", "Вид на жительство"),
        ]),
    ];

    public int Order => 0;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<ReferenceDbContext>();

        foreach (var (code, name, hierarchical, entries) in Dictionaries)
        {
            var dictionary = await db.Dictionaries.SingleOrDefaultAsync(d => d.Code == code, ct);
            if (dictionary is null)
            {
                dictionary = ReferenceDictionary.Create(code, name, hierarchical, isSystem: true);
                db.Dictionaries.Add(dictionary);
                await db.SaveChangesAsync(ct);
            }

            var existing = await db.Entries.Where(e => e.DictionaryId == dictionary.Id).Select(e => e.Code).ToListAsync(ct);
            var order = 0;
            foreach (var (entryCode, entryName) in entries)
            {
                order += 10;
                if (!existing.Contains(entryCode))
                {
                    db.Entries.Add(DictionaryEntry.Create(dictionary, entryCode, entryName, order, Since, null, null, []));
                }
            }

            await db.SaveChangesAsync(ct);
        }
    }
}
