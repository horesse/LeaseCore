import type { ProductVersion } from "@/api/types";
import { Badge } from "@/components/ui/badge";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { previousDay } from "./product-page";

const statusBadge = {
    Draft: <Badge variant="draft">черновик</Badge>,
    Published: <Badge variant="success">опубликована</Badge>,
    Archived: <Badge variant="secondary">в архиве</Badge>,
} as const;

/** PRD-3 version history: periods are shown inclusive, the last day in force is the day before «valid_to». */
export function VersionsTab({ versions, onOpen }: { versions: ProductVersion[]; onOpen: (number: number) => void }) {
    const sorted = [...versions].sort((a, b) => b.number - a.number);
    return (
        <Table data-testid="versions-table">
            <TableHeader>
                <TableRow>
                    <TableHead className="w-24">Версия</TableHead>
                    <TableHead className="w-36">Статус</TableHead>
                    <TableHead className="w-36">Действует с</TableHead>
                    <TableHead className="w-36">Действует по</TableHead>
                    <TableHead>Опубликована</TableHead>
                </TableRow>
            </TableHeader>
            <TableBody>
                {sorted.map((v) => (
                    <TableRow key={v.id} className="cursor-pointer" onClick={() => onOpen(v.number)}>
                        <TableCell className="font-medium">
                            <button type="button" className="hover:underline" onClick={() => onOpen(v.number)}>
                                Версия {v.number}
                            </button>
                        </TableCell>
                        <TableCell>{statusBadge[v.status]}</TableCell>
                        <TableCell className="tabular">{v.validFrom ? formatDate(v.validFrom) : EMPTY}</TableCell>
                        <TableCell className="tabular">{v.validTo ? formatDate(previousDay(v.validTo)) : v.validFrom ? "бессрочно" : EMPTY}</TableCell>
                        <TableCell className="tabular">{v.publishedAt ? formatMoment(v.publishedAt) : EMPTY}</TableCell>
                    </TableRow>
                ))}
            </TableBody>
        </Table>
    );
}
