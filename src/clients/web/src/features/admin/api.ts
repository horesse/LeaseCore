import { keepPreviousData } from "@tanstack/react-query";
import {
    useAccessAssignmentAssign,
    useAccessAssignmentClose,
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
import type { AssignmentRow } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { formatDate } from "@/lib/format";

export { depthOf, useAccount, useEmployeeAccess, useOrgUnits } from "@/features/structure/queries";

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
