import { useState } from "react";
import { getBillingPreviewImportUrl } from "@/api/generated/payments/payments";
import type { StatementPreview, StatementRowStatus } from "@/api/generated/model";
import { upload } from "@/api/client";
import { useMutation } from "@tanstack/react-query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Modal } from "@/components/common/modal";
import { Pagination, paginate } from "@/components/common/pagination";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { SelectField } from "@/components/ui/select-field";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatDate, formatMoney } from "@/lib/format";
import { matchLabels, usePaymentMutations } from "./api";
import type { StatementImport } from "@/api/generated/model";

const rowLabels: Record<StatementRowStatus, string> = {
    Matched: "Найден договор",
    Unmatched: "В очередь",
    Duplicate: "Дубликат",
};

export function StatementPreviewDialog({ file, onReplace, onClose, onImported }: {
    file: File;
    onReplace: () => void;
    onClose: () => void;
    onImported: (result: StatementImport) => void;
}) {
    const [preview, setPreview] = useState<StatementPreview | null>(null);
    const [filter, setFilter] = useState<StatementRowStatus | "all">("all");
    const [page, setPage] = useState(1);
    const { importStatement } = usePaymentMutations();
    const check = useMutation({
        mutationFn: () => upload<StatementPreview>(getBillingPreviewImportUrl(), file),
        onSuccess: setPreview,
    });

    const rows = preview?.rows ?? [];
    const filtered = filter === "all" ? rows : rows.filter((row) => row.status === filter);
    const fresh = rows.filter((row) => row.status !== "Duplicate").length;
    const count = (status: StatementRowStatus) => rows.filter((row) => row.status === status).length;
    const pending = check.isPending || importStatement.isPending;
    return (
        <Modal open onClose={() => !pending && onClose()} size="wide" title="Загрузить выписку"
            footer={<>
                <Button variant="outline" disabled={pending} onClick={onClose}>Отмена</Button>
                {preview
                    ? <Button data-testid="confirm-statement" pending={importStatement.isPending} disabled={!fresh || !!preview.errors.length}
                        onClick={() => importStatement.mutate(file, { onSuccess: onImported })}>Загрузить платежи ({fresh})</Button>
                    : <Button pending={check.isPending} onClick={() => check.mutate()}>Проверить строки</Button>}
            </>}>
            <div className="flex items-center justify-between gap-3">
                <strong className="wrap-anywhere">{file.name}</strong>
                <Button size="sm" variant="outline" disabled={pending} onClick={onReplace}>Заменить файл</Button>
            </div>
            <ErrorBanner error={check.error ?? importStatement.error} />
            {preview && <>
                {!!preview.errors.length && <ul role="alert" className="max-h-40 list-disc overflow-auto border border-red-200 bg-red-50 py-3 pl-8 text-red-800">
                    {preview.errors.map((error, index) => <li key={index}>{error}</li>)}
                </ul>}
                <SelectField aria-label="Строки выписки" value={filter} onChange={(value) => {
                    setFilter(value as typeof filter);
                    setPage(1);
                }}>
                    <option value="all">Все ({rows.length})</option>
                    <option value="Matched">Найден договор ({count("Matched")})</option>
                    <option value="Unmatched">В очередь ({count("Unmatched")})</option>
                    <option value="Duplicate">Дубликаты ({count("Duplicate")})</option>
                </SelectField>
                <div className="max-h-[45vh] overflow-auto">
                    <Table>
                        <TableHeader><TableRow>{["Строка", "Дата", "Плательщик", "Сумма", "Договор", "Результат"].map((label) => <TableHead key={label}>{label}</TableHead>)}</TableRow></TableHeader>
                        <TableBody>{paginate(filtered, page, 25).map((row) => <TableRow key={row.line}>
                            <TableCell>{row.line}</TableCell>
                            <TableCell>{formatDate(row.date)}</TableCell>
                            <TableCell>{row.payer}</TableCell>
                            <TableCell className="tabular whitespace-nowrap">{formatMoney(row.amount)} {row.currency}</TableCell>
                            <TableCell>{row.contractNumber ?? "—"}</TableCell>
                            <TableCell><Badge>{row.matchedBy ? matchLabels[row.matchedBy] : rowLabels[row.status]}</Badge></TableCell>
                        </TableRow>)}</TableBody>
                    </Table>
                </div>
                <Pagination total={filtered.length} page={page} size={25} onPage={setPage} />
            </>}
        </Modal>
    );
}
