import { useQuery } from "@tanstack/react-query";
import { useAccountGetCurrentUser } from "@/api/generated/account/account";
import { employeeMe, getEmployeeMeQueryKey } from "@/api/generated/employees/employees";
import { orNull } from "@/api/query";

export const Roles = {
    ReferenceAdmin: "reference-admin",
    ProductOwner: "product-owner",
    DealManager: "deal-manager",
    Compliance: "compliance-officer",
    Accountant: "accountant",
    Partner: "partner",
    /** ORG-9: sees sensitive data unmasked. */
    PiiRead: "pii.read",
    /** ORG-22: heads a unit and approves requests for access to it; not a Keycloak role. */
    UnitHead: "unit-head",
} as const;

/** The paid functions of a company's plan (LeaseCore.SharedKernel.Tenancy.Features); the core has no flag. */
export const Features = {
    OrgStructure: "org-structure",
    Informing: "informing",
} as const;

export type Feature = (typeof Features)[keyof typeof Features];

const staff: string[] = [Roles.ReferenceAdmin, Roles.ProductOwner, Roles.DealManager, Roles.Compliance, Roles.Accountant, Roles.UnitHead];

/** Who is signed in: roles from the token (via /api/me) and the employee card for «табельный – ФИО». */
export function useSession() {
    const me = useAccountGetCurrentUser({ query: { staleTime: Infinity } });
    // A user without an employee card (a partner) gets 404.
    const employee = useQuery({
        queryKey: getEmployeeMeQueryKey(),
        queryFn: ({ signal }) => orNull(employeeMe({ signal })),
        staleTime: Infinity,
    });

    const roles = me.data?.roles ?? [];
    const features = me.data?.features ?? [];
    return {
        me: me.data,
        employee: employee.data ?? null,
        isLoading: me.isLoading,
        error: me.error,
        has: (role: string) => roles.includes(role),
        /** The company's plan includes a paid function ({@link Features}). */
        hasFeature: (feature: Feature) => features.includes(feature),
        /** The company is suspended: reads work, writes answer 423 (X3 of the design). */
        readOnly: me.data?.readOnly ?? false,
        /** Sees the company's banners about its subscription and the pages of the functions it has not bought. */
        isAdmin: roles.includes(Roles.ReferenceAdmin),
        isStaff: roles.some((r) => staff.includes(r)),
        /** ORG-8: an external partner (agent or supplier) with its own narrow set of sections. */
        isPartner: roles.includes(Roles.Partner) && !roles.some((r) => staff.includes(r)),
    };
}
