import { useQuery } from "@tanstack/react-query";
import { useAccountGetCurrentUser } from "@/api/generated/account/account";
import { employeeMe, getEmployeeMeQueryKey } from "@/api/generated/employees/employees";
import { orNull } from "@/api/query";

/** The permissions of the role constructor (LeaseCore.SharedKernel.Security.Permissions): what /api/me lists. */
export const Permissions = {
    PartyRead: "party.read",
    PartyWrite: "party.write",
    /** ORG-9: sees sensitive data unmasked. */
    PartyPii: "party.pii",
    PartyCheck: "party.check",
    ApplicationRead: "application.read",
    ApplicationWrite: "application.write",
    ApplicationApprove: "application.approve",
    ContractRead: "contract.read",
    ContractPrepare: "contract.prepare",
    ContractConclude: "contract.conclude",
    ContractRevise: "contract.revise",
    ContractTerminate: "contract.terminate",
    PaymentRead: "payment.read",
    PaymentAllocate: "payment.allocate",
    ProductWrite: "product.write",
    ReferenceWrite: "reference.write",
    InformingWrite: "informing.write",
    StructureWrite: "structure.write",
    /** ORG-22: decides on requests for access to a unit. */
    AccessApprove: "access.approve",
    AccessAdmin: "access.admin",
    AuditRead: "audit.read",
} as const;

export type Permission = (typeof Permissions)[keyof typeof Permissions];

/** The paid functions of a company's plan (LeaseCore.SharedKernel.Tenancy.Features); the core has no flag. */
export const Features = {
    OrgStructure: "org-structure",
    Informing: "informing",
} as const;

export type Feature = (typeof Features)[keyof typeof Features];

/**
 * Who is signed in: the permissions OpenFGA gives them (via /api/me; one held in some units only counts, the record's
 * own actions say where) and the employee card for «табельный – ФИО».
 */
export function useSession() {
    const me = useAccountGetCurrentUser({ query: { staleTime: Infinity } });
    // A user without an employee card (a partner) gets 404.
    const employee = useQuery({
        queryKey: getEmployeeMeQueryKey(),
        queryFn: ({ signal }) => orNull(employeeMe({ signal })),
        staleTime: Infinity,
    });

    const permissions = me.data?.permissions ?? [];
    const features = me.data?.features ?? [];
    return {
        me: me.data,
        employee: employee.data ?? null,
        isLoading: me.isLoading,
        error: me.error,
        has: (permission: Permission) => permissions.includes(permission),
        /** The company's plan includes a paid function ({@link Features}). */
        hasFeature: (feature: Feature) => features.includes(feature),
        /** The company is suspended: reads work, writes answer 423 (X3 of the design). */
        readOnly: me.data?.readOnly ?? false,
        /** Sees the company's banners about its subscription and the pages of the functions it has not bought. */
        isAdmin: permissions.includes(Permissions.AccessAdmin),
        isStaff: me.data?.staff ?? false,
        /** ORG-8: an external partner (agent or supplier) with its own narrow set of sections. */
        isPartner: (me.data?.partner ?? false) && !(me.data?.staff ?? false),
    };
}
