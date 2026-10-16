import { Link } from "@tanstack/react-router";
import { Pencil, Plus } from "lucide-react";
import { useOrgEmployeeList } from "@/api/generated/parties/parties";
import type { OrgEmployeeDto, PartyDto } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { ErrorBanner } from "@/components/common/error-banner";
import { Box } from "@/components/common/page-header";
import { EMPTY, formatDate, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { Pill } from "./registers";

/** How many days ahead an expiring power of attorney is announced. */
export const POA_WARNING_DAYS = 30;

/** Whole days from today to an ISO date; negative when it has passed. */
export function daysUntil(iso: string): number {
    const day = (s: string) => {
        const [y, m, d] = s.slice(0, 10).split("-").map(Number);
        return Date.UTC(y, m - 1, d);
    };
    return Math.round((day(iso) - day(today())) / 86_400_000);
}

/** «Ковалёв Андрей Петрович» → «Ковалёв А. П.». */
export function shortName(name: string): string {
    const [last, ...rest] = name.trim().split(/\s+/);
    return [last, ...rest.map((w) => `${w.charAt(0).toUpperCase()}.`)].join(" ");
}

/** The employee no longer works there as of today. */
export const hasLeft = (e: Pick<OrgEmployeeDto, "leftOn">) => !!e.leftOn && e.leftOn <= today();

/** A current employee's power of attorney that runs out within {@link POA_WARNING_DAYS} days, not yet expired. */
export function expiringSoon(e: OrgEmployeeDto): number | null {
    if (e.authority !== "PowerOfAttorney" || !e.powerOfAttorney || hasLeft(e)) return null;
    const days = daysUntil(e.powerOfAttorney.validUntil);
    return days >= 0 && days <= POA_WARNING_DAYS ? days : null;
}

/** The organization's employees, for the tab and its count on the card. */
export function useOrgEmployees(partyId: number, enabled: boolean) {
    return useOrgEmployeeList(partyId, { query: { enabled } });
}

/**
 * Design canvas P4, tab «Сотрудники организации»: people who act for the organization (sign, write, work in the
 * partner cabinet), with their authority and a warning for a power of attorney about to expire. Contacts come masked
 * from the server without pii.read (ORG-9).
 */
export function OrgEmployeesTab({ party }: { party: PartyDto }) {
    const employees = useOrgEmployees(party.id, true);
    // ORG-20: adding and editing go with editing the party.
    const canEdit = party.actions.includes("Edit");
    const partyId = String(party.id);
    const items = [...(employees.data ?? [])].sort((a, b) => Number(hasLeft(a)) - Number(hasLeft(b)) || a.name.localeCompare(b.name, "ru"));
    const expiring = items.filter((e) => expiringSoon(e) !== null);

    return (
        <div className="flex flex-col gap-3">
            <div className="flex items-center justify-between gap-3">
                <p className="text-[13px] text-muted-foreground">Люди, которые действуют от имени организации: подписывают договоры и ведут переписку.</p>
                {canEdit && (
                    <Button asChild>
                        <Link to="/parties/$partyId/employees/new" params={{ partyId }}>
                            <Plus aria-hidden /> Добавить сотрудника
                        </Link>
                    </Button>
                )}
            </div>
            {expiring.map((e) => (
                <div
                    key={e.id}
                    role="alert"
                    className="flex items-center justify-between gap-3 rounded-[10px] border border-orange-200 bg-orange-50 px-4 py-2.5 text-[13px] text-orange-800"
                >
                    <span>
                        Доверенность {shortName(e.name)} истекает {formatDate(e.powerOfAttorney!.validUntil)}: после этой даты она не сможет подписывать договоры.
                    </span>
                    {canEdit && (
                        <Link
                            to="/parties/$partyId/employees/$employeeId"
                            params={{ partyId, employeeId: String(e.id) }}
                            className="shrink-0 font-medium underline-offset-4 hover:underline"
                        >
                            Продлить
                        </Link>
                    )}
                </div>
            ))}
            <ErrorBanner error={employees.error} />
            {employees.isLoading ? (
                <Skeleton className="h-32" />
            ) : items.length === 0 ? (
                <div className="rounded-xl border bg-card px-8 py-8 text-center text-[13px] text-muted-foreground">Сотрудников пока нет.</div>
            ) : (
                <Box>
                    <Table aria-label="Сотрудники организации">
                        <TableHeader>
                            <TableRow>
                                <TableHead>ФИО</TableHead>
                                <TableHead>Должность</TableHead>
                                <TableHead>Контакты</TableHead>
                                <TableHead>Полномочия</TableHead>
                                {canEdit && <TableHead className="w-10" />}
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {items.map((e) => {
                                const left = hasLeft(e);
                                return (
                                    <TableRow key={e.id} className={cn("h-[58px] align-top", left && "text-muted-foreground")}>
                                        <TableCell>
                                            <span className="flex flex-col">
                                                <Link
                                                    to="/parties/$partyId/employees/$employeeId"
                                                    params={{ partyId, employeeId: String(e.id) }}
                                                    className={cn("font-medium hover:underline", left && "text-muted-foreground")}
                                                >
                                                    {e.name}
                                                </Link>
                                                <span className="tabular text-xs text-muted-foreground">
                                                    {left ? `не работает с ${formatDate(e.leftOn)}` : e.since ? `с ${formatDate(e.since)}` : null}
                                                </span>
                                            </span>
                                        </TableCell>
                                        <TableCell>
                                            <span className="flex flex-col">
                                                <span>{e.position}</span>
                                                {e.department && <span className="text-xs text-muted-foreground">{e.department}</span>}
                                            </span>
                                        </TableCell>
                                        <TableCell>
                                            <span className="flex flex-col text-xs leading-normal text-zinc-600">
                                                {!e.workPhone && !e.workEmail && EMPTY}
                                                {e.workPhone && <span className="tabular">{e.workPhone}</span>}
                                                {e.workEmail && <span>{e.workEmail}</span>}
                                            </span>
                                        </TableCell>
                                        <TableCell>
                                            <Authority employee={e} left={left} />
                                        </TableCell>
                                        {canEdit && (
                                            <TableCell className="text-right">
                                                <Link
                                                    to="/parties/$partyId/employees/$employeeId"
                                                    params={{ partyId, employeeId: String(e.id) }}
                                                    aria-label={`Изменить: ${e.name}`}
                                                    className="inline-flex size-7 items-center justify-center rounded-md text-muted-foreground hover:bg-accent hover:text-foreground"
                                                >
                                                    <Pencil className="size-3.5" aria-hidden />
                                                </Link>
                                            </TableCell>
                                        )}
                                    </TableRow>
                                );
                            })}
                        </TableBody>
                    </Table>
                </Box>
            )}
            <p className="text-[13px] text-muted-foreground">
                Телефоны и почта скрыты частично: полные данные видит тот, у кого есть право на персональные данные.
            </p>
        </div>
    );
}

/** Design P4: the signing right as a badge, green by the charter, orange for a power of attorney about to end. */
function Authority({ employee, left }: { employee: OrgEmployeeDto; left: boolean }) {
    const poa = employee.authority === "PowerOfAttorney" ? employee.powerOfAttorney : null;
    if (employee.authority === "None" || (!poa && employee.authority !== "Charter")) return <span className="text-muted-foreground">{EMPTY}</span>;
    const expired = !!poa && daysUntil(poa.validUntil) < 0;
    const soon = expiringSoon(employee) !== null;
    const tone =
        left || expired
            ? "border-red-200 bg-red-50 text-red-700"
            : soon
              ? "border-orange-200 bg-orange-50 text-orange-800"
              : employee.authority === "Charter"
                ? "border-green-200 bg-green-50 text-green-700"
                : "";
    return (
        <span className="flex flex-col items-start gap-1 text-[13px]">
            <Pill className={cn("tabular", tone)}>
                {poa ? `Доверенность до ${formatDate(poa.validUntil)}${expired ? " · истекла" : ""}` : "Подписант по уставу"}
            </Pill>
            {poa && !expired && !left && (
                <span className="text-xs text-muted-foreground">
                    № {poa.number}
                    {poa.scope && ` · ${poa.scope}`}
                </span>
            )}
        </span>
    );
}
