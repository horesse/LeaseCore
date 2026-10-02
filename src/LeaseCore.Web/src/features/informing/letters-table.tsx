import { Link } from "@tanstack/react-router";
import { Paperclip } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatMoment } from "@/lib/format";
import type { LetterRow } from "@/api/generated/model";
import { modeLabels } from "./api";
import { LetterStatusBadge } from "./layout";

/** Letters of the journal, newest first: when, which subscription, which contract, to whom, and what happened. */
export function LettersTable({ letters, showContract = true }: { letters: LetterRow[]; showContract?: boolean }) {
    return (
        <Table aria-label="Письма">
            <TableHeader>
                <TableRow>
                    <TableHead className="w-36">Время</TableHead>
                    <TableHead>Подписка</TableHead>
                    {showContract && <TableHead>Договор</TableHead>}
                    <TableHead>Получатель</TableHead>
                    <TableHead className="w-24">Режим</TableHead>
                    <TableHead className="w-14">
                        <Paperclip className="size-3.5" aria-label="Вложения" />
                    </TableHead>
                    <TableHead>Результат</TableHead>
                </TableRow>
            </TableHeader>
            <TableBody>
                {letters.map((l) => (
                    <TableRow key={l.id} data-testid="letter-row">
                        <TableCell className="text-[13px] tabular">
                            {formatMoment(l.sentAt ?? l.sendAt)}
                            {!l.sentAt && l.status === "Queued" && <div className="text-xs text-muted-foreground">запланировано</div>}
                        </TableCell>
                        <TableCell className="text-[13px]">
                            <Link to="/informing/letters/$letterId" params={{ letterId: String(l.id) }} className="font-medium hover:underline">
                                {l.subject ?? l.subscriptionName}
                            </Link>
                            <div className="text-xs text-muted-foreground">
                                {l.subscriptionName}
                                {l.repeat > 0 && `, повтор ${l.repeat}`}
                            </div>
                        </TableCell>
                        {showContract && (
                            <TableCell className="text-[13px]">
                                <Link to="/contracts/$contractId" params={{ contractId: String(l.contractId) }} className="font-mono hover:underline">
                                    {l.contractNumber}
                                </Link>
                                <div className="text-xs text-muted-foreground">{l.clientName}</div>
                            </TableCell>
                        )}
                        <TableCell className="text-[13px]">{l.recipient ?? EMPTY}</TableCell>
                        <TableCell>
                            <Badge variant={l.mode === "Urgent" ? "warning" : "outline"}>{modeLabels[l.mode]}</Badge>
                        </TableCell>
                        <TableCell className="text-[13px] tabular">{l.files || EMPTY}</TableCell>
                        <TableCell className="text-[13px]">
                            <LetterStatusBadge status={l.status} />
                            {l.reason && l.status !== "Sent" && <div className="mt-1 max-w-80 text-xs text-muted-foreground">{l.reason}</div>}
                        </TableCell>
                    </TableRow>
                ))}
            </TableBody>
        </Table>
    );
}
