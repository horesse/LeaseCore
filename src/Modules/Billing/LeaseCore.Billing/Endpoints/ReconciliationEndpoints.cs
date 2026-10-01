using System.Globalization;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;
using LeaseCore.Billing.Persistence;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Pdf;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.Billing.Endpoints;

/// <summary>PAY-11: the act with the contract it is for.</summary>
public sealed record ReconciliationView(
    long ContractId, string ContractNumber, string ClientName, string? ClientUnp, string Currency, string LessorName, Reconciliation Act);

/// <summary>PAY-11: the reconciliation act of a contract for a period, on screen and as a printed form (docx).</summary>
internal static class ReconciliationEndpoints
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static void Map(IEndpointRouteBuilder app)
    {
        var billing = app.MapGroup("/api/billing/contracts/{contractId:long}").WithTags("Billing");

        billing.MapGet("/reconciliation", async Task<Results<Ok<ReconciliationView>, NotFound>> (
                long contractId, DateOnly from, DateOnly to, BillingDbContext db, IConfiguration configuration, CancellationToken ct) =>
                await BuildAsync(db, configuration, contractId, from, to, ct) is { } view ? TypedResults.Ok(view) : TypedResults.NotFound())
            .RequireAuthorization(Policies.Staff);

        billing.MapGet("/reconciliation.docx", async Task<Results<FileContentHttpResult, NotFound>> (
                long contractId, DateOnly from, DateOnly to, BillingDbContext db, IConfiguration configuration, CancellationToken ct) =>
            {
                if (await BuildAsync(db, configuration, contractId, from, to, ct) is not { } view)
                {
                    return TypedResults.NotFound();
                }

                return TypedResults.File(
                    DocxReport.Render(Report(view)),
                    "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                    FileName(view));
            })
            .RequireAuthorization(Policies.Staff);

        // DOC-4: the act as PDF.
        billing.MapGet("/reconciliation.pdf", async Task<Results<FileContentHttpResult, NotFound>> (
                long contractId, DateOnly from, DateOnly to, BillingDbContext db, IConfiguration configuration, IPdfConverter pdf, CancellationToken ct) =>
            {
                if (await BuildAsync(db, configuration, contractId, from, to, ct) is not { } view)
                {
                    return TypedResults.NotFound();
                }

                var bytes = await pdf.ConvertDocxAsync(DocxReport.Render(Report(view)), FileName(view), ct);
                return TypedResults.File(bytes, "application/pdf", FileName(view, "pdf"));
            })
            .RequireAuthorization(Policies.Staff);
    }

    /// <summary>«Акт сверки AGRO-2026-000001 01.01.2026–30.06.2026.docx».</summary>
    internal static string FileName(ReconciliationView view, string extension = "docx") =>
        string.Create(CultureInfo.InvariantCulture, $"Акт сверки {view.ContractNumber} {view.Act.From:dd.MM.yyyy}–{view.Act.To:dd.MM.yyyy}.{extension}");

    /// <returns><c>null</c> when the contract has no account or is not visible.</returns>
    internal static async Task<ReconciliationView?> BuildAsync(
        BillingDbContext db, IConfiguration configuration, long contractId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber > 3660)
        {
            throw new DomainValidationException("Период задан неверно.", new Dictionary<string, string[]> { ["to"] = ["Конец периода не раньше начала, период не длиннее 10 лет."] });
        }

        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.ContractId == contractId, ct);
        return account is null ? null : await BuildAsync(db, configuration, account, from, to, ct);
    }

    /// <summary>The act of an account already found (Informing reads it with no caller).</summary>
    internal static async Task<ReconciliationView> BuildAsync(
        BillingDbContext db, IConfiguration configuration, Account account, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var charges = await db.Charges.AsNoTracking().Where(c => c.AccountId == account.Id && c.CancelledAt == null)
            .Select(c => new ActCharge(c.Kind, c.Number, c.DueDate, c.Amount))
            .ToListAsync(ct);
        var payments = await db.Payments.AsNoTracking().Where(p => p.AccountId == account.Id && p.ReversedAt == null && p.ContractAmount != null)
            .ToListAsync(ct);
        var refunds = await db.Refunds.AsNoTracking().Where(r => r.AccountId == account.Id).ToListAsync(ct);
        var moves = payments
            .Select(p => new ActPayment(p.ValueDate, p.ContractAmount!.Value, PaymentText(p, account.Currency)))
            .Concat(refunds.Select(r => new ActPayment(r.Date, r.Amount, $"Возврат переплаты: {r.Reason}", Refund: true)))
            .ToList();
        var act = ReconciliationAct.Build(from, to, charges, moves, ChargeText);
        return new ReconciliationView(
            account.ContractId, account.ContractNumber, account.ClientName, account.ClientUnp, account.Currency,
            configuration["Company:Name"] ?? "Лизингодатель", act);
    }

    private static string ChargeText(ActCharge c) => c.Kind switch
    {
        ChargeKind.Advance => "Авансовый платёж",
        ChargeKind.Lease => $"Лизинговый платёж № {c.Number}",
        ChargeKind.Buyout => "Выкупная стоимость",
        ChargeKind.Commission => "Комиссия",
        ChargeKind.Penalty => string.Create(Ru, $"Пеня за {c.Due:dd.MM.yyyy}"),
        _ => c.Kind.ToString(),
    };

    private static string PaymentText(Payment p, string currency) =>
        string.Create(Ru, $"Оплата{(p.DocumentNumber is { } n ? $", п/п № {n}" : "")}{(p.Currency != currency ? $" ({p.Amount:#,0.00} {p.Currency})" : "")}")
        + (p.Refunded > 0 ? string.Create(Ru, $", из них возвращено {p.Refunded:#,0.00}") : "");

    internal static Report Report(ReconciliationView view)
    {
        var act = view.Act;
        string Money(decimal value) => value == 0 ? "" : value.ToString("#,0.00", Ru);
        string Balance(decimal value) => value switch
        {
            > 0 => string.Create(Ru, $"задолженность {view.ClientName} перед {view.LessorName} {value:#,0.00} {view.Currency}"),
            < 0 => string.Create(Ru, $"задолженность {view.LessorName} перед {view.ClientName} (переплата) {-value:#,0.00} {view.Currency}"),
            _ => "задолженности нет",
        };

        var rows = new List<IReadOnlyList<ReportCell>>
        {
            new ReportCell[] { new(""), new("Сальдо на начало периода", Bold: true), new(Money(Math.Max(act.Opening, 0)), true, true), new(Money(Math.Max(-act.Opening, 0)), true, true) },
        };
        rows.AddRange(act.Lines.Select(l => (IReadOnlyList<ReportCell>)
            [new(l.Date.ToString("dd.MM.yyyy", Ru)), new(l.Document), new(Money(l.Debit), true), new(Money(l.Credit), true)]));
        rows.Add([new(""), new("Обороты за период", Bold: true), new(Money(act.Debit), true, true), new(Money(act.Credit), true, true)]);
        rows.Add([new(""), new("Сальдо на конец периода", Bold: true), new(Money(Math.Max(act.Closing, 0)), true, true), new(Money(Math.Max(-act.Closing, 0)), true, true)]);

        return new Report(
            "Акт сверки взаимных расчётов",
            [
                string.Create(Ru, $"за период с {act.From:dd.MM.yyyy} по {act.To:dd.MM.yyyy}"),
                $"между {view.LessorName} и {view.ClientName}{(view.ClientUnp is { } unp ? $" (УНП {unp})" : "")}",
                $"по договору лизинга № {view.ContractNumber}, суммы в {view.Currency}",
            ],
            new ReportTable(["Дата", "Документ", "Дебет", "Кредит"], [1400, 4800, 1700, 1700], rows),
            [string.Create(Ru, $"На {act.To:dd.MM.yyyy} {Balance(act.Closing)}.")],
            [
                [view.LessorName, "", "____________________ / ____________ /", "М. П."],
                [view.ClientName, "", "____________________ / ____________ /", "М. П."],
            ]);
    }
}
