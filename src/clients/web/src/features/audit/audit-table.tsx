import { Link } from "@tanstack/react-router";
import { Badge } from "@/components/ui/badge";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatMoment } from "@/lib/format";
import type { AuditAction, AuditChange, AuditEntryDto as AuditEntry } from "@/api/generated/model";
import { EVENT_FIELD, describeAction, entityLabel } from "./api";

const actionTones: Record<AuditAction, string> = {
    Added: "bg-green-100 text-green-800",
    Modified: "bg-zinc-100 text-zinc-700",
    Deleted: "bg-red-100 text-red-800",
    Recorded: "bg-indigo-50 text-indigo-800",
};

/** Where the object of an entry opens: its aggregate's card, when there is one. */
function ObjectLink({ entry }: { entry: AuditEntry }) {
    const label = `${entityLabel(entry.entity)}${entry.entityId !== null ? ` №${entry.entityId}` : ""}`;
    const id = String(entry.rootId ?? entry.entityId ?? "");
    const root = entry.rootEntity ?? entry.entity;
    const className = "hover:underline";
    if (!id) return <>{label}</>;
    switch (root) {
        case "contracts.Contract":
            return (
                <Link to="/contracts/$contractId" params={{ contractId: id }} search={{ tab: "history" }} className={className}>
                    {label}
                </Link>
            );
        case "origination.Application":
            return (
                <Link to="/applications/$applicationId" params={{ applicationId: id }} className={className}>
                    {label}
                </Link>
            );
        case "parties.Party":
            return (
                <Link to="/parties/$partyId" params={{ partyId: id }} className={className}>
                    {label}
                </Link>
            );
        default:
            return <>{label}</>;
    }
}

function Change({ change, action }: { change: AuditChange; action: AuditAction }) {
    const value = (v: string | null) => (v === null || v === "" ? EMPTY : v);
    return (
        <li className="flex min-w-0 gap-2 text-[13px]" data-testid="audit-change">
            <span className="shrink-0 font-mono text-xs leading-5 text-muted-foreground">{change.field}</span>
            {change.opaque ? (
                <span className="text-muted-foreground">изменено</span>
            ) : action === "Modified" ? (
                <span className="min-w-0 break-words">
                    <span className="text-muted-foreground line-through decoration-zinc-300">{value(change.old)}</span> → {value(change.new)}
                </span>
            ) : (
                <span className="min-w-0 break-words">{value(action === "Deleted" ? change.old : change.new)}</span>
            )}
        </li>
    );
}

/**
 * CMN-3: audit entries, newest first: when, who, what and field by field how. The correlation id groups a request with
 * the messages it caused; a click filters the journal by it.
 */
export function AuditTable({ entries, showObject = true, onCorrelation }: { entries: AuditEntry[]; showObject?: boolean; onCorrelation?: (id: string) => void }) {
    return (
        <Table aria-label="Журнал изменений">
            <TableHeader>
                <TableRow>
                    <TableHead className="w-40">Когда</TableHead>
                    <TableHead className="w-52">Кто</TableHead>
                    {showObject && <TableHead className="w-60">Объект</TableHead>}
                    <TableHead className="w-28">Действие</TableHead>
                    <TableHead>Что изменилось</TableHead>
                    <TableHead className="w-28">Запрос</TableHead>
                </TableRow>
            </TableHeader>
            <TableBody>
                {entries.map((e) => (
                    <TableRow key={e.id} data-testid="audit-row" className="align-top">
                        <TableCell className="tabular">{formatMoment(e.occurredAt)}</TableCell>
                        <TableCell>{e.userId === "system" ? <span className="text-muted-foreground">Система</span> : (e.userName ?? e.userId)}</TableCell>
                        {showObject && (
                            <TableCell>
                                <ObjectLink entry={e} />
                            </TableCell>
                        )}
                        <TableCell>
                            <Badge className={actionTones[e.action]}>{describeAction(e)}</Badge>
                            {!showObject && e.entity !== e.rootEntity && <div className="mt-1 text-xs text-muted-foreground">{entityLabel(e.entity)}</div>}
                        </TableCell>
                        <TableCell>
                            {fields(e).length === 0 ? (
                                <span className="text-muted-foreground">{EMPTY}</span>
                            ) : (
                                <ul className="flex flex-col gap-0.5">
                                    {fields(e).map((c) => (
                                        <Change key={c.field} change={c} action={e.action} />
                                    ))}
                                </ul>
                            )}
                        </TableCell>
                        <TableCell>
                            {e.correlationId &&
                                (onCorrelation ? (
                                    <button type="button" title={e.correlationId} className="font-mono text-xs text-muted-foreground hover:text-foreground hover:underline" onClick={() => onCorrelation(e.correlationId!)}>
                                        {e.correlationId.slice(0, 8)}
                                    </button>
                                ) : (
                                    <span title={e.correlationId} className="font-mono text-xs text-muted-foreground">
                                        {e.correlationId.slice(0, 8)}
                                    </span>
                                ))}
                        </TableCell>
                    </TableRow>
                ))}
            </TableBody>
        </Table>
    );
}

/** The changes to list: an event's name is already its badge. */
const fields = (e: AuditEntry) => (e.action === "Recorded" ? e.changes.filter((c) => c.field !== EVENT_FIELD) : e.changes);
