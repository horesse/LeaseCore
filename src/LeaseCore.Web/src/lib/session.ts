import { useQuery } from "@tanstack/react-query";
import { ApiError, get } from "@/api/client";
import type { CurrentEmployee, Me } from "@/api/types";

export const Roles = {
    ReferenceAdmin: "reference-admin",
    ProductOwner: "product-owner",
    DealManager: "deal-manager",
    Compliance: "compliance-officer",
    Accountant: "accountant",
    Partner: "partner",
    /** ORG-9: sees sensitive data unmasked. */
    PiiRead: "pii.read",
} as const;

const staff: string[] = [Roles.ReferenceAdmin, Roles.ProductOwner, Roles.DealManager, Roles.Compliance, Roles.Accountant];

/** Who is signed in: roles from the token (via /api/me) and the employee card for «табельный – ФИО». */
export function useSession() {
    const me = useQuery({ queryKey: ["me"], queryFn: () => get<Me>("/api/me"), staleTime: Infinity });
    const employee = useQuery({
        queryKey: ["me", "employee"],
        queryFn: async () => {
            try {
                return await get<CurrentEmployee>("/api/employees/me");
            } catch (error) {
                if (error instanceof ApiError && error.status === 404) return null;
                throw error;
            }
        },
        staleTime: Infinity,
    });

    const roles = me.data?.roles ?? [];
    return {
        me: me.data,
        employee: employee.data ?? null,
        isLoading: me.isLoading,
        error: me.error,
        has: (role: string) => roles.includes(role),
        isStaff: roles.some((r) => staff.includes(r)),
        /** ORG-8: an external partner (agent or supplier) with its own narrow set of sections. */
        isPartner: roles.includes(Roles.Partner) && !roles.some((r) => staff.includes(r)),
    };
}
