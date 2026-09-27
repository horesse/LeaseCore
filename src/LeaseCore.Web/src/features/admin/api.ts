import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ApiError, get, post, put } from "@/api/client";
import type { Employee, OrgUnit, Person } from "@/api/types";

export function useOrgUnits() {
    return useQuery({ queryKey: ["org-units"], queryFn: () => get<OrgUnit[]>("/api/org-units"), staleTime: 60_000 });
}

/** Depth in the ltree path: «hq.minsk.minsk1» is 2. */
export const depthOf = (unit: OrgUnit) => unit.path.split(".").length - 1;

/** ORG-11: a move of a unit and its background job; completedAt is null while the records are moving. */
export interface UnitMove {
    id: number;
    unitId: number;
    unitName: string;
    fromPath: string;
    toPath: string;
    requestedByName: string | null;
    requestedAt: string;
    completedAt: string | null;
    records: number | null;
}

export function useOrgUnitMutations() {
    const client = useQueryClient();
    return {
        create: useMutation({
            mutationFn: (body: { parentId: number | null; code: string; name: string; validFrom: string }) => post<OrgUnit>("/api/org-units", body),
            onSuccess: () => client.invalidateQueries({ queryKey: ["org-units"] }),
        }),
        update: useMutation({
            mutationFn: ({ id, ...body }: { id: number; name: string; validFrom: string; validTo: string | null }) => put<OrgUnit>(`/api/org-units/${id}`, body),
            onSuccess: () => client.invalidateQueries({ queryKey: ["org-units"] }),
        }),
        move: useMutation({
            mutationFn: ({ id, parentId }: { id: number; parentId: number }) => post<UnitMove>(`/api/org-units/${id}/move`, { parentId }),
            onSuccess: () => {
                void client.invalidateQueries({ queryKey: ["org-units"] });
                void client.invalidateQueries({ queryKey: ["unit-moves"] });
            },
        }),
    };
}

/** ORG-11: the latest moves; asked again every few seconds while one is running. */
export function useUnitMoves() {
    return useQuery({
        queryKey: ["unit-moves"],
        queryFn: () => get<UnitMove[]>("/api/org-units/moves"),
        refetchInterval: (query) => (query.state.data?.some((m) => !m.completedAt) ? 3_000 : false),
    });
}

export function useEmployees() {
    return useQuery({ queryKey: ["employees"], queryFn: () => get<Employee[]>("/api/employees") });
}

export interface Assignment {
    unitId: number;
    unitPath: string;
    from: string;
    to: string | null;
}

export function useAssignments(id: number | undefined) {
    return useQuery({ queryKey: ["employees", id, "assignments"], queryFn: () => get<Assignment[]>(`/api/employees/${id}/assignments`), enabled: id !== undefined });
}

/** A Keycloak account (вне ТЗ) and the employee it is bound to, if any. */
export interface Account {
    subject: string;
    login: string;
    fullName: string | null;
    email: string | null;
    enabled: boolean;
    employeeId: number | null;
    boundTo: string | null;
}

/** A Keycloak account created with the employee: the user signs in with a temporary password and sets their own. */
export interface NewAccount {
    login: string;
    email: string | null;
    roles: string[];
}

/** The answer to a hire or a correction: a created account's temporary password is shown once. */
export type SavedEmployee = Employee & { temporaryPassword: string | null };

/** The account by login or by subject; null when Keycloak has no such user. */
export function useAccount(by: { login?: string; subject?: string }) {
    const query = by.subject ? `subject=${encodeURIComponent(by.subject)}` : by.login ? `login=${encodeURIComponent(by.login)}` : null;
    return useQuery({
        queryKey: ["accounts", query],
        queryFn: async () => {
            try {
                return await get<Account>(`/api/employees/accounts?${query}`);
            } catch (e) {
                if (e instanceof ApiError && e.status === 404) return null;
                throw e;
            }
        },
        enabled: query !== null,
        retry: false,
    });
}

export interface HireEmployee {
    partyId: number | null;
    person: Person | null;
    personnelNumber: string;
    accountSubject: string | null;
    newAccount: NewAccount | null;
    position: string;
    unitId: number | null;
    from: string;
}

export interface UpdateEmployee {
    personnelNumber: string;
    position: string;
    accountSubject: string | null;
    newAccount: NewAccount | null;
    hiredOn: string;
    /** The unit of the first assignment; null keeps it. */
    unitId: number | null;
}

export function useEmployeeMutations() {
    const client = useQueryClient();
    const invalidate = () => Promise.all([client.invalidateQueries({ queryKey: ["employees"] }), client.invalidateQueries({ queryKey: ["parties"] })]);
    return {
        hire: useMutation({ mutationFn: (body: HireEmployee) => post<SavedEmployee>("/api/employees", body), onSuccess: invalidate }),
        update: useMutation({
            mutationFn: ({ id, ...body }: UpdateEmployee & { id: number }) => put<SavedEmployee>(`/api/employees/${id}`, body),
            onSuccess: () => Promise.all([invalidate(), client.invalidateQueries({ queryKey: ["accounts"] })]),
        }),
        transfer: useMutation({
            mutationFn: ({ id, unitId, date }: { id: number; unitId: number; date: string }) => post<Employee>(`/api/employees/${id}/transfer`, { unitId, date }),
            onSuccess: invalidate,
        }),
        dismiss: useMutation({
            mutationFn: ({ id, date }: { id: number; date: string }) => post<Employee>(`/api/employees/${id}/dismiss`, { date }),
            onSuccess: invalidate,
        }),
    };
}
