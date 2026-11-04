namespace LeaseCore.SharedKernel.Security;

/// <summary>
/// Authorization policy names. Every endpoint must require one of them. A permission policy passes when the caller holds
/// the permission in some unit or in the whole company (<see cref="Permissions"/>); which records it may change is then
/// the unit scope's question (ORG-19).
/// </summary>
public static class Policies
{
    public const string Authenticated = nameof(Authenticated);

    /// <summary>An employee of the company who works here now.</summary>
    public const string Staff = nameof(Staff);

    /// <summary>ORG-8: staff or a partner. Visibility filters decide what a partner sees behind such an endpoint.</summary>
    public const string Workspace = nameof(Workspace);

    /// <summary>ORG-8: creates clients: <see cref="Permissions.PartyWrite"/> or a partner (an agent; checked by the endpoint).</summary>
    public const string PartyOriginate = "party.originate";

    /// <summary>ORG-8: creates applications: <see cref="Permissions.ApplicationWrite"/> or a partner (an agent; checked by the endpoint).</summary>
    public const string ApplicationOriginate = "application.originate";

    public const string PartyRead = Permissions.PartyRead;
    public const string PartyWrite = Permissions.PartyWrite;
    public const string PartyPii = Permissions.PartyPii;
    public const string PartyCheck = Permissions.PartyCheck;
    public const string ApplicationRead = Permissions.ApplicationRead;
    public const string ApplicationWrite = Permissions.ApplicationWrite;
    public const string ApplicationApprove = Permissions.ApplicationApprove;
    public const string ContractRead = Permissions.ContractRead;
    public const string ContractPrepare = Permissions.ContractPrepare;
    public const string ContractConclude = Permissions.ContractConclude;
    public const string ContractRevise = Permissions.ContractRevise;
    public const string ContractTerminate = Permissions.ContractTerminate;
    public const string PaymentRead = Permissions.PaymentRead;
    public const string PaymentAllocate = Permissions.PaymentAllocate;
    public const string ProductWrite = Permissions.ProductWrite;
    public const string ReferenceWrite = Permissions.ReferenceWrite;
    public const string InformingWrite = Permissions.InformingWrite;
    public const string StructureWrite = Permissions.StructureWrite;
    public const string AccessApprove = Permissions.AccessApprove;
    public const string AccessAdmin = Permissions.AccessAdmin;
    public const string AuditRead = Permissions.AuditRead;
}
