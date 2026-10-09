import { Link } from "@tanstack/react-router";
import type { JournalEntryDto } from "@/api/generated/model";
import { EmptyState } from "@/components/common/empty-state";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatMoment } from "@/lib/format";
import { actorName, journalAction } from "@/lib/labels";

/** O4: who did what; the journal only grows. */
export function JournalTable({ entries, showTenant = true }: { entries: JournalEntryDto[]; showTenant?: boolean }) {
    if (entries.length === 0) return <EmptyState title="Записей нет" />;
    return (
        <Table>
            <TableHeader>
                <TableRow>
                    <TableHead className="w-40">Когда</TableHead>
                    <TableHead className="w-40">Кто</TableHead>
                    <TableHead className="w-48">Действие</TableHead>
                    {showTenant && <TableHead className="w-40">Арендатор</TableHead>}
                    <TableHead>Подробности</TableHead>
                </TableRow>
            </TableHeader>
            <TableBody>
                {entries.map((e) => (
                    <TableRow key={e.id} className="h-auto">
                        <TableCell className="py-2 font-mono text-xs whitespace-nowrap text-muted-foreground">{formatMoment(e.at)}</TableCell>
                        <TableCell className="py-2">
                            <Link to="/journal" search={{ actor: e.actor }} className="hover:underline">
                                {actorName(e.actor)}
                            </Link>
                        </TableCell>
                        <TableCell className="py-2 font-medium">{journalAction(e.action)}</TableCell>
                        {showTenant && (
                            <TableCell className="py-2">
                                {e.tenantId ? (
                                    <Link to="/tenants/$id" params={{ id: e.tenantId }} className="font-mono text-xs hover:underline">
                                        {e.tenantId}
                                    </Link>
                                ) : (
                                    <span className="text-muted-foreground">все</span>
                                )}
                            </TableCell>
                        )}
                        <TableCell className="py-2 text-muted-foreground">{e.details}</TableCell>
                    </TableRow>
                ))}
            </TableBody>
        </Table>
    );
}
