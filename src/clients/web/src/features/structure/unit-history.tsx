import { useQuery } from "@tanstack/react-query";
import { auditSearch } from "@/api/generated/audit/audit";
import type { AuditEntryDto as AuditEntry, EmployeeDto as Employee, OrgUnitDto as OrgUnit } from "@/api/generated/model";
import { apiKey } from "@/api/query";
import { Skeleton } from "@/components/ui/skeleton";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Box } from "@/components/common/page-header";
import { formatDate } from "@/lib/format";
import { shortName, useOrgUnits } from "./api";

interface Event {
    key: string;
    date: string;
    what: string;
    detail?: string;
    who: string;
}

/**
 * Design S4: what happened to the unit, newest first, in words: created, renamed, a new head, closed, moved, payment
 * details changed. Read from the audit journal (CMN-3) of the unit and of its payment settings.
 */
export function UnitHistory({ unit, employees }: { unit: OrgUnit; employees: Employee[] }) {
    const units = useOrgUnits();
    const history = useQuery({
        queryKey: [...apiKey("/api/audit"), "org-unit", unit.id],
        queryFn: async ({ signal }) => {
            const [own, payment] = await Promise.all(
                ["parties.OrgUnit", "parties.UnitPaymentSettings"].map((entity) => auditSearch({ entity, entityId: unit.id, pageSize: 100 }, { signal })),
            );
            return [...own.items, ...payment.items].sort((a, b) => (a.occurredAt < b.occurredAt ? 1 : -1));
        },
    });
    if (history.isLoading) return <Skeleton className="h-40 max-w-[860px]" />;
    if (history.error) return <ErrorBanner error={history.error} />;

    const unitName = (id: string | null) => (id ? (units.data?.find((u) => String(u.id) === id)?.name ?? `№${id}`) : "—");
    const person = (id: string | null) => {
        const e = id ? employees.find((x) => String(x.id) === id) : undefined;
        return e ? shortName(e.fullName) : id ? `сотрудник №${id}` : "не назначен";
    };
    const events = (history.data ?? []).flatMap((entry) => describe(entry, unitName, person));
    if (events.length === 0) return <EmptyState title="Изменений пока нет" />;

    return (
        <Box className="max-w-[860px]" aria-label="История подразделения">
            {events.map((e) => (
                <div key={e.key} className="grid grid-cols-[110px_minmax(0,1fr)] gap-3.5 border-b px-[18px] py-3.5 text-[13px] last:border-b-0">
                    <span className="tabular text-muted-foreground">{formatDate(e.date)}</span>
                    <span className="flex flex-col gap-[3px]">
                        <b className="font-semibold">{e.what}</b>
                        {e.detail && <span className="text-zinc-600 dark:text-zinc-400">{e.detail}</span>}
                        <span className="text-xs text-muted-foreground">{e.who}</span>
                    </span>
                </div>
            ))}
        </Box>
    );
}

function describe(entry: AuditEntry, unitName: (id: string | null) => string, person: (id: string | null) => string): Event[] {
    const who = entry.userName ?? (entry.userId && entry.userId !== "system" ? entry.userId : "Система, начальная загрузка");
    const date = entry.occurredAt.slice(0, 10);
    const change = (field: string) => entry.changes.find((c) => c.field === field);
    const event = (what: string, detail?: string): Event => ({ key: `${entry.id}-${what}`, date, what, detail, who });

    if (entry.entity === "parties.UnitPaymentSettings") {
        return [
            entry.action === "Deleted"
                ? event("Реквизиты оплаты как у вышестоящего", "Свои реквизиты удалены")
                : event(entry.action === "Added" ? "Заданы свои реквизиты оплаты" : "Изменены реквизиты оплаты", change("Recipient")?.new ?? undefined),
        ];
    }
    if (entry.action === "Added") {
        const parent = change("ParentId")?.new ?? null;
        return [event("Создано подразделение", parent ? `В составе «${unitName(parent)}»` : "Головная организация")];
    }

    const events: Event[] = [];
    const name = change("Name");
    if (name) events.push(event("Переименовано", `${name.old} → ${name.new}`));
    const head = change("HeadEmployeeId");
    if (head) events.push(event(head.new ? "Сменился руководитель" : "Руководитель снят", `${person(head.old)} → ${person(head.new)}`));
    const parent = change("ParentId");
    if (parent) events.push(event("Перенесено", `${unitName(parent.old)} → ${unitName(parent.new)}`));
    const to = change("ValidTo");
    if (to) events.push(event(to.new ? "Закрыто" : "Снова действует", to.new ? `Действует по ${formatDate(to.new)}` : `Было закрыто с ${formatDate(to.old)}`));
    const from = change("ValidFrom");
    if (from) events.push(event("Изменена дата начала", `${formatDate(from.old)} → ${formatDate(from.new)}`));
    return events;
}
