using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Informing.Usage;

/// <summary>The quota «Письма в месяц»: the letters sent to clients since the first day of the month, of every unit.</summary>
[SystemHandler("A quota of the plan counts every letter of the company, past the units the caller sees.")]
internal sealed class EmailsMeter(InformingDbContext db) : IUsageMeter
{
    public string Resource => QuotaResources.Emails;

    public Task<long> MeasureAsync(UsageMonth month, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(month);
        return db.Letters.IgnoreQueryFilters().AsNoTracking().LongCountAsync(l => l.Status == LetterStatus.Sent && l.SentAt >= month.Start, ct);
    }
}
