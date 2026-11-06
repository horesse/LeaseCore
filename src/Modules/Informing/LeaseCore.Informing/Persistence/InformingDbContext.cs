using LeaseCore.Informing.Domain;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Informing.Persistence;

public sealed class InformingDbContext(DbContextOptions<InformingDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, InformingModule.Schema)
{
    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    public DbSet<Template> Templates => Set<Template>();

    public DbSet<AttachmentFile> Files => Set<AttachmentFile>();

    public DbSet<Letter> Letters => Set<Letter>();

    public DbSet<InformingSettings> Settings => Set<InformingSettings>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("ltree");

        modelBuilder.Entity<Subscription>(b =>
        {
            b.Property(s => s.Id).UseIdentityByDefaultColumn();
            b.Property(s => s.Name).HasMaxLength(Subscription.NameMaxLength);
            b.Property(s => s.Event).HasConversion<string>().HasMaxLength(40);
            b.Property(s => s.Mode).HasConversion<string>().HasMaxLength(20);
            b.Property(s => s.Conditions).HasJsonbConversion();
            b.Property(s => s.Formula).HasMaxLength(2000);
            b.Property(s => s.Attachments).HasJsonbConversion();
            b.Property(s => s.UpdatedByName).HasMaxLength(200);
            b.Property(s => s.Version).IsConcurrencyToken();
            b.HasIndex(s => s.Event);
            b.HasOne<Template>().WithMany().HasForeignKey(s => s.TemplateId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Template>(b =>
        {
            b.Property(t => t.Id).UseIdentityByDefaultColumn();
            b.Property(t => t.Name).HasMaxLength(Template.NameMaxLength);
            b.HasIndex(t => t.Name).IsUnique();
            b.Property(t => t.Subject).HasMaxLength(Template.SubjectMaxLength);
            b.Property(t => t.Body).HasMaxLength(Template.BodyMaxLength);
            b.Property(t => t.UpdatedByName).HasMaxLength(200);
        });

        modelBuilder.Entity<AttachmentFile>(b =>
        {
            b.Property(f => f.Id).UseIdentityByDefaultColumn();
            b.Property(f => f.Name).HasMaxLength(255);
            b.Property(f => f.ContentType).HasMaxLength(100);
            b.Property(f => f.StorageKey).HasMaxLength(200);
            b.Property(f => f.UploadedByName).HasMaxLength(200);
        });

        modelBuilder.Entity<Letter>(b =>
        {
            b.Property(l => l.Id).UseIdentityByDefaultColumn();
            b.Property(l => l.SubscriptionName).HasMaxLength(Subscription.NameMaxLength);
            b.Property(l => l.Event).HasConversion<string>().HasMaxLength(40);
            b.Property(l => l.OccurrenceKey).HasMaxLength(100);
            b.Property(l => l.ContractNumber).HasMaxLength(60);
            b.Property(l => l.ClientName).HasMaxLength(500);
            b.Property(l => l.Data).HasJsonbObjectConversion();
            b.Property(l => l.Mode).HasConversion<string>().HasMaxLength(20);
            b.Property(l => l.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(l => l.Reason).HasMaxLength(2000);
            b.Property(l => l.Recipient).HasMaxLength(500);
            b.Property(l => l.Subject).HasMaxLength(Template.SubjectMaxLength + 200);
            b.Property(l => l.Files).HasJsonbConversion();
            b.Property(l => l.History).HasJsonbConversion();
            b.Ignore(l => l.IsComposed);

            // One letter per subscription, occurrence and repeat, however often the event comes.
            b.HasIndex(l => new { l.SubscriptionId, l.OccurrenceKey, l.Repeat }).IsUnique();
            b.HasIndex(l => new { l.Status, l.SendAt });
            b.HasIndex(l => l.ContractId);
            b.HasIndex(l => l.CreatedAt);
            b.HasIndex(l => l.OwnerUnitPath).HasMethod("gist");
        });

        modelBuilder.Entity<InformingSettings>(b =>
        {
            b.ToTable("settings");
            b.Property(s => s.Id).ValueGeneratedNever();
            b.Property(s => s.TimeZone).HasMaxLength(64);
            b.Property(s => s.SenderName).HasMaxLength(200);
            b.Property(s => s.SenderAddress).HasMaxLength(320);
            b.Property(s => s.ReplyTo).HasMaxLength(320);
            b.Property(s => s.Signature).HasMaxLength(InformingSettings.SignatureMaxLength);
            b.Property(s => s.QuietFrom).HasMaxLength(5);
            b.Property(s => s.QuietTo).HasMaxLength(5);
            b.Property(s => s.UpdatedByName).HasMaxLength(200);
        });
    }
}
