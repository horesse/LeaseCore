import { useQuery } from "@tanstack/react-query";
import {
    employeeAccounts,
    useEmployeeBindAccount,
    getEmployeeAccountsQueryKey,
    useEmployeeAssignments,
    useEmployeeDismiss,
    useEmployeeHire,
    useEmployeeTransfer,
    useEmployeeUpdate,
} from "@/api/generated/employees/employees";
import { useAccessAssignmentEmployee } from "@/api/generated/access/access";
import { useOrgUnitCreate, useOrgUnitList, useOrgUnitMove, useOrgUnitMoves, useOrgUnitUpdate } from "@/api/generated/org-units/org-units";
import type { EmployeeAccountsParams, OrgUnitDto } from "@/api/generated/model";
import { orNull, useInvalidate } from "@/api/query";

export function useOrgUnits() {
    return useOrgUnitList({ query: { staleTime: 60_000 } });
}

/** Depth in the ltree path: «hq.minsk.minsk1» is 2. */
export const depthOf = (unit: OrgUnitDto) => unit.path.split(".").length - 1;

export function useOrgUnitMutations() {
    const invalidate = useInvalidate();
    // The prefix covers the tree and the moves.
    const mutation = { onSuccess: () => invalidate("/api/org-units") };
    return {
        create: useOrgUnitCreate({ mutation }),
        update: useOrgUnitUpdate({ mutation }),
        move: useOrgUnitMove({ mutation }),
    };
}

/** ORG-11: the latest moves; asked again every few seconds while one is running. */
export function useUnitMoves() {
    return useOrgUnitMoves({ query: { refetchInterval: (query) => (query.state.data?.some((m) => !m.completedAt) ? 3_000 : false) } });
}

export function useAssignments(id: number | undefined) {
    return useEmployeeAssignments(id ?? 0, { query: { enabled: id !== undefined } });
}

/** The account by login or by subject; null when Keycloak has no such user. */
export function useAccount(by: { login?: string; subject?: string }) {
    const params: EmployeeAccountsParams | null = by.subject ? { subject: by.subject } : by.login ? { login: by.login } : null;
    return useQuery({
        queryKey: getEmployeeAccountsQueryKey(params ?? undefined),
        queryFn: ({ signal }) => orNull(employeeAccounts(params ?? undefined, { signal })),
        enabled: params !== null,
        retry: false,
    });
}

export function useEmployeeMutations() {
    const invalidate = useInvalidate();
    // An employee is a party too; the prefix covers assignments and accounts as well.
    const mutation = { onSuccess: () => invalidate("/api/employees", "/api/parties", "/api/access") };
    return {
        hire: useEmployeeHire({ mutation }),
        update: useEmployeeUpdate({ mutation }),
        transfer: useEmployeeTransfer({ mutation }),
        dismiss: useEmployeeDismiss({ mutation }),
        bindAccount: useEmployeeBindAccount({ mutation }),
    };
}

/** Design A2, S2: the base role and the assignments of an employee. */
export function useEmployeeAccess(id: number | undefined | null) {
    return useAccessAssignmentEmployee(id ?? 0, { query: { enabled: !!id } });
}
