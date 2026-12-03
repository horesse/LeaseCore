import { Badge } from "@/components/common/detail-ui";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY } from "@/lib/format";
import type { LetterRow, LetterStatus } from "@/api/generated/model";
import { statusLabels } from "./api";

const tones: Record<LetterStatus, string> = {
    Queued: "",
    Sent: "border-green-200 bg-green-50 text-green-800",
    Skipped: "bg-zinc-100 text-zinc-600",
    Failed: "border-red-200 bg-red-50 text-red-800",
};

function time(iso: string): string {
    return new Date(iso).toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit" });
}

/** «08.10 09:41», with the year when it is not this one. */
function when(iso: string): string {
    const d = new Date(iso);
    const day = d.toLocaleDateString("ru-RU", d.getFullYear() === new Date().getFullYear() ? { day: "2-digit", month: "2-digit" } : undefined);
    return `${day} ${time(iso)}`;
}

/** Design I5: the status pill; a queued letter says when it goes. */
export function LetterStatusBadge({ letter }: { letter: Pick<LetterRow, "status" | "sendAt" | "awaitingEmail"> }) {
    const label = letter.status === "Queued" ? `В очереди · ${time(letter.sendAt)}` : letter.awaitingEmail ? "Ждёт почту" : statusLabels[letter.status];
    return <Badge className={tones[letter.status]}>{label}</Badge>;
}

/** Design I5: letters, newest first: when, to whom, the subject, the subscription, the contract and the status. */
export function LettersTable({ letters, showContract = true, onOpen }: { letters: LetterRow[]; showContract?: boolean; onOpen: (id: number) => void }) {
    return (
        <Table aria-label="Письма">
            <TableHeader>
                <TableRow>
                    <TableHead className="w-[110px]">Когда</TableHead>
                    <TableHead>Получатель</TableHead>
                    <TableHead>Тема</TableHead>
                    <TableHead>Подписка</TableHead>
                    {showContract && <TableHead>Договор</TableHead>}
                    <TableHead>Статус</TableHead>
                </TableRow>
            </TableHeader>
            <TableBody>
                {letters.map((l) => (
                    <TableRow key={l.id} data-testid="letter-row" className="cursor-pointer" onClick={() => onOpen(l.id)}>
                        <TableCell className="text-[13px] whitespace-nowrap text-zinc-600 tabular">{when(l.sentAt ?? l.sendAt)}</TableCell>
                        <TableCell className="text-[13px]">
                            <button type="button" className="text-left font-medium hover:underline" onClick={(e) => (e.stopPropagation(), onOpen(l.id))}>
                                {l.clientName}
                            </button>
                            <div className="text-xs text-muted-foreground">{l.recipient ?? "почта не указана"}</div>
                        </TableCell>
                        <TableCell className="text-[13px] text-zinc-700">{l.subject ?? EMPTY}</TableCell>
                        <TableCell className="text-[13px] text-zinc-600">
                            {l.subscriptionName}
                            {l.repeat > 0 && <span className="text-muted-foreground">, повтор {l.repeat}</span>}
                        </TableCell>
                        {showContract && <TableCell className="font-mono text-xs whitespace-nowrap">{l.contractNumber}</TableCell>}
                        <TableCell className="text-[13px]">
                            <LetterStatusBadge letter={l} />
                            {l.reason && l.status !== "Sent" && <div className="mt-1 max-w-64 truncate text-xs text-muted-foreground" title={l.reason}>{l.reason}</div>}
                        </TableCell>
                    </TableRow>
                ))}
            </TableBody>
        </Table>
    );
}
