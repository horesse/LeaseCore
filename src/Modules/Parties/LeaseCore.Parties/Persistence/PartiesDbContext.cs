using Hindsight;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Directory;
using LeaseCore.Parties.Domain;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Persistence;

public sealed class PartiesDbContext(DbContextOptions<PartiesDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, PartiesModule.Schema)
{
    /// <summary>Explicit ids below this value are reserved for seed data (e.g. the partner in the realm's <c>party_id</c>).</summary>
    public const long FirstGeneratedId = 100_000;

    public DbSet<OrgUnit> OrgUnits => Set<OrgUnit>();

    /// <summary>ORG-11: moves of units and their background jobs.</summary>
    public DbSet<UnitMove> UnitMoves => Set<UnitMove>();

    /// <summary>ORG-16: units with payment methods of their own; the rest inherit them up the tree.</summary>
    public DbSet<UnitPaymentSettings> UnitPaymentSettings => Set<UnitPaymentSettings>();

    public DbSet<Party> Parties => Set<Party>();

    public DbSet<Employee> Employees => Set<Employee>();

    /// <summary>ORG-18: access of an employee to another unit for a while; OpenFGA holds the active ones.</summary>
    public DbSet<UnitAccessGrant> UnitAccessGrants => Set<UnitAccessGrant>();

    public DbSet<EmployeeUnitRole> EmployeeUnitRoles => Set<EmployeeUnitRole>();

    public DbSet<UnitAccessRequest> UnitAccessRequests => Set<UnitAccessRequest>();

    /// <summary>Design A5, A6: the roles of the constructor.</summary>
    public DbSet<AccessRole> AccessRoles => Set<AccessRole>();

    /// <summary>Design A7, A8: the roles of employees, where and for how long; OpenFGA holds them as tuples with a period.</summary>
    public DbSet<AccessAssignment> AccessAssignments => Set<AccessAssignment>();

    /// <summary>Design A9: units that take requests of access otherwise than by default.</summary>
    public DbSet<UnitAccessSettings> UnitAccessSettings => Set<UnitAccessSettings>();

    public DbSet<PrivacyPolicyConfiguration> PrivacyPolicy => Set<PrivacyPolicyConfiguration>();
    public DbSet<PrivacyConsent> PrivacyConsents => Set<PrivacyConsent>();
    public DbSet<PrivacyRequest> PrivacyRequests => Set<PrivacyRequest>();

    /// <summary>ORG-8, design A3: the accounts of partners and the party each is linked to.</summary>
    public DbSet<PartnerAccount> PartnerAccounts => Set<PartnerAccount>();

    /// <summary>ORG-13: the clients as every employee sees them (a view, read only).</summary>
    public DbSet<ClientDirectoryRow> ClientDirectory => Set<ClientDirectoryRow>();

    /// <summary>Design P4, P5: people who act for the client and partner organizations.</summary>
    public DbSet<OrgEmployee> OrgEmployees => Set<OrgEmployee>();

    /// <summary>CMN-2: the files of a party.</summary>
    public DbSet<PartyFile> PartyFiles => Set<PartyFile>();

    /// <summary>PER-6: append-only; the party's history of compliance decisions.</summary>
    public DbSet<ComplianceDecision> ComplianceDecisions => Set<ComplianceDecision>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("ltree");

        modelBuilder.Entity<PrivacyPolicyConfiguration>(b =>
        {
            b.ToTable("privacy_policy", table => table.HasCheckConstraint("ck_privacy_policy_singleton", "id = 1"));
            b.Property(p => p.Id).ValueGeneratedNever();
            b.Property(p => p.Revision).IsConcurrencyToken();
            b.Property(p => p.Draft).HasJsonbObjectConversion();
            b.Property(p => p.Published).HasJsonbObjectConversion();
            b.HasData(new { Id = PrivacyPolicyConfiguration.SingletonId, Revision = 0 });
        });

        modelBuilder.Entity<PrivacyConsent>(b =>
        {
            b.ToTable("privacy_consents");
            b.Property(c => c.Id).UseIdentityByDefaultColumn();
            b.Property(c => c.Purpose).HasMaxLength(200);
            b.Property(c => c.NoticeVersion).HasMaxLength(64);
            b.Property(c => c.EvidenceReference).HasMaxLength(120);
            b.Property(c => c.WithdrawalReference).HasMaxLength(120);
            b.Property(c => c.RecordedBy).HasMaxLength(64);
            b.Property(c => c.WithdrawalRecordedBy).HasMaxLength(64);
            b.Property(c => c.WithdrawnAt).IsConcurrencyToken();
            b.HasIndex(c => new { c.PartyId, c.EvidenceReference }).IsUnique();
        });

        modelBuilder.Entity<PrivacyRequest>(b =>
        {
            b.ToTable("privacy_requests");
            b.Property(r => r.Id).UseIdentityByDefaultColumn();
            b.Property(r => r.Kind).HasConversion<string>().HasMaxLength(30);
            b.Property(r => r.Outcome).HasConversion<string>().HasMaxLength(20);
            b.Property(r => r.IntakeReference).HasMaxLength(120);
            b.Property(r => r.VerificationReference).HasMaxLength(120);
            b.Property(r => r.DecisionReference).HasMaxLength(120);
            b.Property(r => r.ReplyReference).HasMaxLength(120);
            b.Property(r => r.RegisteredBy).HasMaxLength(64);
            b.Property(r => r.ClosedBy).HasMaxLength(64);
            b.Property(r => r.ClosedAt).IsConcurrencyToken();
            b.Property(r => r.CopiesErasedBy).HasMaxLength(64);
            b.Property(r => r.CopiesErasureReference).HasMaxLength(120);
            b.Property(r => r.CopiesErasedAt).IsConcurrencyToken();
            b.Property(r => r.Locations).HasJsonbConversion();
            b.HasIndex(r => new { r.PartyId, r.IntakeReference }).IsUnique();
        });

        modelBuilder.Entity<PendingAdministrator>(b =>
        {
            b.ToTable("pending_administrators");
            b.Property(a => a.Id).UseIdentityByDefaultColumn();
            b.Property(a => a.AccountSubject).HasMaxLength(64);
            b.Property(a => a.Email).HasMaxLength(200);
            b.Property(a => a.LastName).HasMaxLength(100);
            b.Property(a => a.FirstName).HasMaxLength(100);
            b.Property(a => a.MiddleName).HasMaxLength(100);
            b.Property(a => a.PersonnelNumber).HasMaxLength(20);
            b.HasIndex(a => a.AccountSubject).IsUnique();
        });

        modelBuilder.Entity<OrgUnit>(b =>
        {
            b.Property(u => u.Id).UseIdentityByDefaultColumn();
            b.Property(u => u.Code).HasMaxLength(64);
            b.Property(u => u.Name).HasMaxLength(200);
            b.HasIndex(u => u.Code).IsUnique();
            b.HasIndex(u => u.Path).HasMethod("gist");
            b.HasOne<OrgUnit>().WithMany().HasForeignKey(u => u.ParentId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(u => u.HeadEmployeeId);
            b.Ignore(u => u.Depth);
        });

        modelBuilder.Entity<UnitPaymentSettings>(b =>
        {
            b.ToTable("unit_payment_settings");
            b.HasKey(s => s.UnitId);
            b.Property(s => s.UnitId).ValueGeneratedNever();
            b.Property(s => s.Recipient).HasMaxLength(400);
            b.Property(s => s.RecipientUnp).HasMaxLength(9);
            b.Property(s => s.PurposeTemplate).HasMaxLength(300);
            b.Property(s => s.Methods).HasJsonbConversion();
            b.HasOne<OrgUnit>().WithOne().HasForeignKey<UnitPaymentSettings>(s => s.UnitId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UnitMove>(b =>
        {
            b.Property(m => m.Id).UseIdentityByDefaultColumn();
            b.Property(m => m.UnitName).HasMaxLength(200);
            b.Property(m => m.FromPath).HasMaxLength(1000);
            b.Property(m => m.ToPath).HasMaxLength(1000);
            b.Property(m => m.RequestedBy).HasMaxLength(64);
            b.Property(m => m.RequestedByName).HasMaxLength(200);
            b.HasIndex(m => m.RequestedAt);
        });

        modelBuilder.Entity<Party>(b =>
        {
            b.Property(p => p.Id).UseIdentityByDefaultColumn().HasIdentityOptions(startValue: FirstGeneratedId);
            b.Property(p => p.Kind).HasConversion<string>().HasMaxLength(20);
            b.Property(p => p.DisplayName).HasMaxLength(400);
            b.Property(p => p.Unp).HasMaxLength(9);
            b.HasIndex(p => p.Unp).IsUnique().HasFilter("unp IS NOT NULL");
            b.Property(p => p.OwnerUnitPath);
            b.HasIndex(p => p.OwnerUnitPath).HasMethod("gist");
            b.HasIndex(p => p.PartnerIds).HasMethod("gin");
            b.HasIndex(p => p.DisplayName);
            b.Property(p => p.Compliance).HasConversion<string>().HasMaxLength(20);

            // Subtype details are table-split complex properties (person_*, organization_* columns),
            // versioned by Hindsight since 1.4.
            b.ComplexProperty(p => p.Person, c =>
            {
                c.Property(x => x.LastName).HasMaxLength(100);
                c.Property(x => x.FirstName).HasMaxLength(100);
                c.Property(x => x.MiddleName).HasMaxLength(100);
                c.Property(x => x.DocumentType).HasMaxLength(40);
                c.Property(x => x.DocumentNumber).HasMaxLength(40);
            });
            b.ComplexProperty(p => p.Organization, c =>
            {
                c.Property(x => x.Name).HasMaxLength(400);
                c.Property(x => x.LegalForm).HasMaxLength(40);
                c.Property(x => x.HeadName).HasMaxLength(200);
                c.Property(x => x.ShortName).HasMaxLength(200);
                c.Property(x => x.HeadPosition).HasMaxLength(200);
                c.Property(x => x.HeadBasis).HasMaxLength(20);
                c.Property(x => x.Registrar).HasMaxLength(400);
                c.Property(x => x.Activity).HasMaxLength(400);
            });

            b.Property(p => p.Roles).HasJsonbConversion();
            b.Property(p => p.Contacts).HasJsonbConversion();
            b.Property(p => p.Addresses).HasJsonbConversion();
            b.Property(p => p.BankAccounts).HasJsonbConversion();
            b.Property(p => p.Client).HasJsonbObjectConversion();
            b.Property(p => p.Partner).HasJsonbObjectConversion();
            b.Property(p => p.ChangeReason).HasMaxLength(500);
            b.HasIndex(p => p.ManagerId);

            // PER-4: every version is kept in parties_history with who and when.
            b.IsTemporal(t => t.HasPeriodStart(TemporalColumns.From).HasPeriodEnd(TemporalColumns.To));
        });

        modelBuilder.Entity<OrgEmployee>(b =>
        {
            b.ToTable("org_employees");
            b.Property(e => e.Id).UseIdentityByDefaultColumn();
            b.Property(e => e.Position).HasMaxLength(200);
            b.Property(e => e.Department).HasMaxLength(200);
            b.Property(e => e.WorkPhone).HasMaxLength(100);
            b.Property(e => e.WorkEmail).HasMaxLength(200);
            b.Property(e => e.Authority).HasConversion<string>().HasMaxLength(20);
            b.Property(e => e.PowerOfAttorney).HasJsonbObjectConversion();

            // A person works for an organization once; the organization's list and the person's jobs are both read.
            b.HasIndex(e => new { e.OrganizationId, e.PersonId }).IsUnique();
            b.HasIndex(e => e.PersonId);
            b.HasOne<Party>().WithMany().HasForeignKey(e => e.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Party>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PartyFile>(b =>
        {
            b.ToTable("party_files");
            b.Property(f => f.Id).UseIdentityByDefaultColumn();
            b.Property(f => f.Name).HasMaxLength(255);
            b.Property(f => f.Kind).HasConversion<string>().HasMaxLength(10);
            b.Property(f => f.StorageKey).HasMaxLength(200);
            b.Property(f => f.UploadedBy).HasMaxLength(64);
            b.Property(f => f.UploadedByName).HasMaxLength(200);
            b.HasIndex(f => f.PartyId);
            b.HasOne<Party>().WithMany().HasForeignKey(f => f.PartyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ComplianceDecision>(b =>
        {
            b.ToTable("compliance_decisions");
            b.Property(d => d.Id).UseIdentityByDefaultColumn();
            b.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(d => d.Comment).HasMaxLength(2000);
            b.Property(d => d.DecidedBy).HasMaxLength(100);
            b.Property(d => d.DecidedByName).HasMaxLength(200);
            b.HasIndex(d => new { d.PartyId, d.DecidedAt });
            b.HasOne<Party>().WithMany().HasForeignKey(d => d.PartyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Employee>(b =>
        {
            b.Property(e => e.Id).UseIdentityByDefaultColumn();
            b.Property(e => e.PersonnelNumber).HasMaxLength(20);
            b.HasIndex(e => e.PersonnelNumber).IsUnique();
            b.Property(e => e.AccountSubject).HasMaxLength(64);
            b.Property(e => e.Position).HasMaxLength(200);
            b.Property(e => e.Contract).HasConversion<string>().HasMaxLength(20);
            b.Property(e => e.WorkEmail).HasMaxLength(255);
            b.Property(e => e.WorkPhone).HasMaxLength(50);
            b.Property(e => e.Extension).HasMaxLength(20);
            b.HasIndex(e => e.AccountSubject).IsUnique();
            b.HasIndex(e => e.PartyId).IsUnique();
            b.HasIndex(e => e.OwnerUnitPath).HasMethod("gist");
            b.HasOne<Party>().WithMany().HasForeignKey(e => e.PartyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<OrgUnit>().WithMany().HasForeignKey(e => e.UnitId).OnDelete(DeleteBehavior.Restrict);

            b.OwnsMany(e => e.Assignments, a =>
            {
                a.ToTable("employee_assignments");
                a.WithOwner().HasForeignKey("EmployeeId");
                a.Property(x => x.Id).UseIdentityByDefaultColumn();
                a.Property(x => x.Position).HasMaxLength(200);
                a.Property(x => x.Order).HasMaxLength(100);
                a.HasKey(x => x.Id);
            });
            b.Navigation(e => e.Assignments).HasField("_assignments").UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<UnitAccessGrant>(b =>
        {
            b.ToTable("unit_access_grants");
            b.Property(g => g.Id).UseIdentityByDefaultColumn();
            b.Property(g => g.Reason).HasMaxLength(500);
            b.Property(g => g.GrantedBy).HasMaxLength(64);
            b.Property(g => g.GrantedByName).HasMaxLength(200);
            b.Property(g => g.RevokedBy).HasMaxLength(64);
            b.Property(g => g.RevokedByName).HasMaxLength(200);
            b.HasIndex(g => new { g.EmployeeId, g.UnitId });
            b.HasIndex(g => g.ExpiresAt).HasFilter("revoked_at IS NULL");
            b.HasOne<Employee>().WithMany().HasForeignKey(g => g.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<OrgUnit>().WithMany().HasForeignKey(g => g.UnitId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<EmployeeUnitRole>(b =>
        {
            b.ToTable("employee_unit_roles");
            b.Property(r => r.Id).UseIdentityByDefaultColumn();
            b.Property(r => r.Role).HasConversion<string>().HasMaxLength(30);
            b.Property(r => r.AssignedBy).HasMaxLength(64);
            b.Property(r => r.AssignedByName).HasMaxLength(200);
            b.Property(r => r.RevokedBy).HasMaxLength(64);
            b.Property(r => r.RevokedByName).HasMaxLength(200);

            // One active assignment of a role to a unit per employee.
            b.HasIndex(r => new { r.EmployeeId, r.UnitId, r.Role }).IsUnique().HasFilter("revoked_at IS NULL");
            b.HasIndex(r => r.UnitId);
            b.HasOne<Employee>().WithMany().HasForeignKey(r => r.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<OrgUnit>().WithMany().HasForeignKey(r => r.UnitId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UnitAccessRequest>(b =>
        {
            b.ToTable("unit_access_requests");
            b.Property(r => r.Id).UseIdentityByDefaultColumn();
            b.Property(r => r.State).HasConversion<string>().HasMaxLength(20);
            b.Property(r => r.Reason).HasMaxLength(500);
            b.Property(r => r.Comment).HasMaxLength(500);
            b.Property(r => r.RequestedBy).HasMaxLength(64);
            b.Property(r => r.RequestedByName).HasMaxLength(200);
            b.Property(r => r.DecidedBy).HasMaxLength(64);
            b.Property(r => r.DecidedByName).HasMaxLength(200);

            // One pending request of an employee per unit; the approvers read the pending ones by unit.
            b.HasIndex(r => new { r.EmployeeId, r.UnitId }).IsUnique().HasFilter("state = 'Pending'");
            b.HasIndex(r => r.UnitId).HasFilter("state = 'Pending'");
            b.HasOne<Employee>().WithMany().HasForeignKey(r => r.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<OrgUnit>().WithMany().HasForeignKey(r => r.UnitId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitAccessGrant>().WithMany().HasForeignKey(r => r.GrantId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccessRole>().WithMany().HasForeignKey(r => r.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AccessRole>(b =>
        {
            b.ToTable("access_roles");
            b.Property(r => r.Id).UseIdentityByDefaultColumn();
            b.Property(r => r.Code).HasMaxLength(40);
            b.Property(r => r.Name).HasMaxLength(100);
            b.Property(r => r.Description).HasMaxLength(500);
            b.Property(r => r.ChangedBy).HasMaxLength(64);
            b.Property(r => r.ChangedByName).HasMaxLength(200);
            b.HasIndex(r => r.Code).IsUnique().HasFilter("code IS NOT NULL");
            b.HasIndex(r => r.Name).IsUnique().HasFilter("deleted_at IS NULL");
            b.Ignore(r => r.IsSystem);
            b.Ignore(r => r.CompanyOnly);
        });

        modelBuilder.Entity<AccessAssignment>(b =>
        {
            b.ToTable("access_assignments");
            b.Property(a => a.Id).UseIdentityByDefaultColumn();
            b.Property(a => a.Basis).HasMaxLength(500);
            b.Property(a => a.AssignedBy).HasMaxLength(64);
            b.Property(a => a.AssignedByName).HasMaxLength(200);
            b.Property(a => a.ClosedBy).HasMaxLength(64);
            b.Property(a => a.ClosedByName).HasMaxLength(200);
            b.HasIndex(a => a.EmployeeId);
            b.HasIndex(a => a.RoleId);
            b.HasIndex(a => a.EndsOn).HasFilter("closed_at IS NULL");
            b.HasOne<Employee>().WithMany().HasForeignKey(a => a.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccessRole>().WithMany().HasForeignKey(a => a.RoleId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<OrgUnit>().WithMany().HasForeignKey(a => a.UnitId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitAccessRequest>().WithMany().HasForeignKey(a => a.RequestId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UnitAccessSettings>(b =>
        {
            b.ToTable("unit_access_settings");
            b.HasKey(s => s.UnitId);
            b.Property(s => s.UnitId).ValueGeneratedNever();
            b.Property(s => s.ChangedBy).HasMaxLength(64);
            b.HasOne<OrgUnit>().WithOne().HasForeignKey<UnitAccessSettings>(s => s.UnitId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PartnerAccount>(b =>
        {
            b.ToTable("partner_accounts");
            b.HasKey(a => a.Subject);
            b.Property(a => a.Subject).HasMaxLength(64);
            b.Property(a => a.LinkedBy).HasMaxLength(64);
            b.Property(a => a.LinkedByName).HasMaxLength(200);
            b.HasIndex(a => a.PartyId);
            b.HasOne<Party>().WithMany().HasForeignKey(a => a.PartyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<OrgEmployee>().WithMany().HasForeignKey(a => a.OrgEmployeeId).OnDelete(DeleteBehavior.Restrict);
        });

        // ORG-13: created by the migration ClientDirectory; EF only reads it.
        modelBuilder.Entity<ClientDirectoryRow>(b =>
        {
            b.ToView("client_directory");
            b.HasKey(r => r.Id);
            b.Property(r => r.Kind).HasConversion<string>();
        });
    }
}
