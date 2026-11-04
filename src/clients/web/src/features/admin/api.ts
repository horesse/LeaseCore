import { keepPreviousData, useQuery } from "@tanstack/react-query";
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
import {
    useAccessAssignmentAssign,
    useAccessAssignmentClose,
    useAccessAssignmentEmployee,
    useAccessRequestApprove,
    useAccessRequestAsk,
    useAccessRequestCancel,
    useAccessRequestReject,
    useAccessRequestSaveSettings,
    useAccessRoleCatalog,
    useAccessRoleCreate,
    useAccessRoleDelete,
    useAccessRoleList,
    useAccessRoleUpdate,
    useAccountAdminBlock,
    useAccountAdminChangeLogin,
    useAccountAdminCreate,
    useAccountAdminEndSessions,
    useAccountAdminLink,
    useAccountAdminResetPassword,
    useAccountAdminSummary,
    useAccountAdminUnblock,
    useAccountAdminUnlink,
} from "@/api/generated/access/access";
import { useOrgUnitCreate, useOrgUnitList, useOrgUnitMove, useOrgUnitMoves, useOrgUnitUpdate } from "@/api/generated/org-units/org-units";
import type { AssignmentRow, EmployeeAccountsParams, OrgUnitDto } from "@/api/generated/model";
import { orNull, useInvalidate } from "@/api/query";
import { formatDate } from "@/lib/format";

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

/** The panel of the section (AdmSide): what needs attention and the sizes of the lists. */
export function useAdminSummary(enabled = true) {
    return useAccountAdminSummary({ query: { enabled, staleTime: 30_000, placeholderData: keepPreviousData } });
}

export function useRoles() {
    return useAccessRoleList({ query: { staleTime: 30_000 } });
}

export function usePermissionCatalog() {
    return useAccessRoleCatalog({ query: { staleTime: Infinity } });
}

/**
 * Every write of the section changes what OpenFGA answers right after the commit: lists and the caller's own /api/me
 * are asked again, and once more a moment later, when the tuples are written.
 */
export function useAccessMutations() {
    const invalidate = useInvalidate();
    const refresh = () => {
        void invalidate("/api/access", "/api/employees", "/api/me");
        setTimeout(() => void invalidate("/api/access", "/api/me"), 1_500);
    };
    const mutation = { onSuccess: refresh };
    return {
        createAccount: useAccountAdminCreate({ mutation }),
        link: useAccountAdminLink({ mutation }),
        unlink: useAccountAdminUnlink({ mutation }),
        block: useAccountAdminBlock({ mutation }),
        unblock: useAccountAdminUnblock({ mutation }),
        endSessions: useAccountAdminEndSessions({ mutation }),
        changeLogin: useAccountAdminChangeLogin({ mutation }),
        resetPassword: useAccountAdminResetPassword({ mutation }),
        createRole: useAccessRoleCreate({ mutation }),
        updateRole: useAccessRoleUpdate({ mutation }),
        deleteRole: useAccessRoleDelete({ mutation }),
        assign: useAccessAssignmentAssign({ mutation }),
        close: useAccessAssignmentClose({ mutation }),
        ask: useAccessRequestAsk({ mutation }),
        approve: useAccessRequestApprove({ mutation }),
        reject: useAccessRequestReject({ mutation }),
        cancel: useAccessRequestCancel({ mutation }),
        saveSettings: useAccessRequestSaveSettings({ mutation }),
    };
}

/** Whole days from today to <paramref name="date"/> (ISO), negative when it has passed. */
export function daysUntil(date: string) {
    const [y, m, d] = date.split("-").map(Number);
    const now = new Date();
    const start = Date.UTC(now.getFullYear(), now.getMonth(), now.getDate());
    return Math.round((Date.UTC(y, m - 1, d) - start) / 86_400_000);
}

/** «через 23 дня», «завтра», «сегодня». */
export function inDays(days: number) {
    if (days <= 0) return "сегодня";
    if (days === 1) return "завтра";
    const n = days % 100 > 10 && days % 100 < 20 ? 5 : days % 10;
    return `через ${days} ${n === 1 ? "день" : n >= 2 && n <= 4 ? "дня" : "дней"}`;
}

/** The end of an assignment as the lists say it. */
export const untilLabel = (a: AssignmentRow) => (a.endsOn ? formatDate(a.endsOn) : "бессрочно");
