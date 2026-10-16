import { useEmployeeGet, useEmployeeList } from "@/api/generated/employees/employees";
import type { EmployeeDto as Employee, EmploymentContract, OrgUnitDto as OrgUnit } from "@/api/generated/model";
import { today } from "@/lib/format";
import { plural } from "@/features/informing/api";

export { plural };
export { useOrgUnits, useOrgUnitMutations, useEmployeeMutations, useAssignments, useAccount, useEmployeeAccess, useUnitMoves, depthOf } from "@/features/admin/api";

export const contractLabels: Record<EmploymentContract, string> = {
    Labor: "Трудовой договор",
    FixedTerm: "Контракт",
    Civil: "Гражданско-правовой договор",
};

export const contracts = Object.keys(contractLabels) as EmploymentContract[];

export function useEmployees() {
    return useEmployeeList({ query: { staleTime: 30_000 } });
}

export function useEmployee(id: number) {
    return useEmployeeGet(id);
}

export const isClosed = (u: OrgUnit) => !!u.validTo && u.validTo <= today();

export const isWorking = (e: Employee) => !e.dismissedOn || e.dismissedOn > today();

/** The unit and every unit under it. */
export const within = (path: string, root: string) => path === root || path.startsWith(`${root}.`);

/** «Петрова И. А.»: the last name and initials of a full name. */
export function shortName(fullName: string): string {
    const [last, ...rest] = fullName.trim().split(/\s+/);
    return [last, ...rest.map((n) => `${n[0]}.`)].join(" ");
}

/** The units above the given one, from the root down. */
export function ancestors(unit: OrgUnit, units: OrgUnit[]): OrgUnit[] {
    const byId = new Map(units.map((u) => [u.id, u]));
    const chain: OrgUnit[] = [];
    for (let p = unit.parentId === null ? undefined : byId.get(unit.parentId); p; p = p.parentId === null ? undefined : byId.get(p.parentId)) chain.unshift(p);
    return chain;
}

/** «Минский филиал › Отдел продаж»: the unit under its parents, without the company at the root. */
export function unitLabel(unit: OrgUnit, units: OrgUnit[]): string {
    return [...ancestors(unit, units).filter((u) => u.parentId !== null), unit].map((u) => u.name).join(" › ");
}

/** The head of the employee's unit, or of the nearest unit above with one; someone else than the employee. */
export function managerOf(unitId: number, units: OrgUnit[], employees: Employee[], self?: number): Employee | undefined {
    const unit = units.find((u) => u.id === unitId);
    if (!unit) return undefined;
    for (const u of [unit, ...ancestors(unit, units).reverse()]) {
        if (u.headEmployeeId !== null && u.headEmployeeId !== undefined && u.headEmployeeId !== self) {
            const head = employees.find((e) => e.id === u.headEmployeeId);
            if (head) return head;
        }
    }
    return undefined;
}

/** «2 года 1 мес.»: how long since the date, in years and months. */
export function tenure(from: string, to: string = today()): string {
    const [fy, fm, fd] = from.split("-").map(Number);
    const [ty, tm, td] = to.split("-").map(Number);
    let months = (ty - fy) * 12 + (tm - fm) - (td < fd ? 1 : 0);
    if (months < 0) months = 0;
    const years = Math.floor(months / 12);
    const rest = months % 12;
    const parts = [years > 0 ? `${years} ${plural(years, "год", "года", "лет")}` : "", rest > 0 || years === 0 ? `${rest} мес.` : ""];
    return parts.filter(Boolean).join(" ");
}

/** The next free personnel number: the largest numeric one plus one, as long as it was. */
export function nextPersonnelNumber(employees: Employee[]): string {
    const numeric = employees.map((e) => e.personnelNumber).filter((n) => /^\d+$/.test(n));
    if (numeric.length === 0) return "000001";
    const width = Math.max(...numeric.map((n) => n.length));
    const next = Math.max(...numeric.map(Number)) + 1;
    return String(next).padStart(width, "0");
}

export const addDays = (iso: string, days: number) => {
    const d = new Date(`${iso}T00:00:00Z`);
    d.setUTCDate(d.getUTCDate() + days);
    return d.toISOString().slice(0, 10);
};
