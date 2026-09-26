import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { get, post } from "@/api/client";
import type { Employee, OrgUnit, Person } from "@/api/types";

export function useOrgUnits() {
    return useQuery({ queryKey: ["org-units"], queryFn: () => get<OrgUnit[]>("/api/org-units"), staleTime: 60_000 });
}

/** Depth in the ltree path: «hq.minsk.minsk1» is 2. */
export const depthOf = (unit: OrgUnit) => unit.path.split(".").length - 1;

export function useOrgUnitMutations() {
    const client = useQueryClient();
    return {
        create: useMutation({
            mutationFn: (body: { parentId: number | null; code: string; name: string; validFrom: string }) => post<OrgUnit>("/api/org-units", body),
            onSuccess: () => client.invalidateQueries({ queryKey: ["org-units"] }),
        }),
    };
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

export interface HireEmployee {
    partyId: number | null;
    person: Person | null;
    personnelNumber: string;
    accountSubject: string;
    position: string;
    unitId: number | null;
    from: string;
}

export function useEmployeeMutations() {
    const client = useQueryClient();
    const invalidate = () => Promise.all([client.invalidateQueries({ queryKey: ["employees"] }), client.invalidateQueries({ queryKey: ["parties"] })]);
    return {
        hire: useMutation({ mutationFn: (body: HireEmployee) => post<Employee>("/api/employees", body), onSuccess: invalidate }),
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
