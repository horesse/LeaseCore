using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Informing.Seeding;

/// <summary>
/// The base letters (<see cref="BaseLetters"/>) of a new stand. Runs once, into a module with no templates yet: what an
/// administrator later edits or deletes is not brought back.
/// </summary>
internal sealed class InformingSeeder : IModuleSeeder
{
    public const string Author = "Базовые письма";

    public int Order => 20;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<InformingDbContext>();
        if (await db.Templates.AnyAsync(ct) || await db.Subscriptions.AnyAsync(ct))
        {
            return;
        }

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var templates = BaseLetters.All.Select(l => Template.Create(l.Name, l.Subject, l.Body, Author, now)).ToList();
        db.Templates.AddRange(templates);
        await db.SaveChangesAsync(ct);

        db.Subscriptions.AddRange(BaseLetters.All.Zip(templates, (l, t) => Subscription.Create(
            new SubscriptionDraft(
                l.Name, l.Event, Enabled: false, l.OffsetDays, WorkingDaysOnly: l.OffsetDays < 0, l.Mode, [], l.Conditions, null, t.Id, l.Attachments, l.RepeatEveryDays, l.RepeatTimes),
            Author,
            now)));
        await db.SaveChangesAsync(ct);
    }
}
