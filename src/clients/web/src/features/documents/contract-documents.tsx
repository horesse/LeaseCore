import { FileText } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError, download } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { getContractDocumentDownloadFileUrl, getContractDocumentDownloadPdfUrl, useContractDocumentList } from "@/api/generated/contracts/contracts";
import type { PrintedDocumentDto as PrintedDocument } from "@/api/generated/model";
import { usePrintDocument } from "./api";

// DOC-4: the PDF is converted from the stored docx on request.
const save = (contractId: number, d: PrintedDocument, toast: ReturnType<typeof useToast>, format: "docx" | "pdf" = "docx") =>
    download(
        format === "pdf" ? getContractDocumentDownloadPdfUrl(contractId, d.id) : getContractDocumentDownloadFileUrl(contractId, d.id),
        format === "pdf" ? d.fileName.replace(/\.docx$/i, "") + ".pdf" : d.fileName,
    ).catch((error: unknown) => toast.error(error instanceof ApiError ? error.summary : "Не удалось скачать файл."));

/** DOC-3: the contract's «Документы» tab (design «E3: печать docx»): what can be printed now and what was printed. */
export function ContractDocuments({ contractId }: { contractId: number }) {
    const toast = useToast();
    const documents = useContractDocumentList(contractId);
    const print = usePrintDocument();

    if (documents.isLoading) return <Skeleton className="h-64" />;

    return (
        <div className="flex gap-6">
            <div className="flex w-[420px] shrink-0 flex-col gap-3">
                <h2 className="text-[15px] font-semibold">Сформировать</h2>
                <ErrorBanner error={documents.error ?? print.error} />
                {documents.data?.available.map((d) => {
                    const disabled = d.reason !== null || print.isPending;
                    return (
                        <div key={d.type} className="flex items-center gap-3 border px-4 py-3.5" data-testid={`print-${d.type}`}>
                            <FileText className="size-7 shrink-0 text-muted-foreground" strokeWidth={1.6} aria-hidden />
                            <div className="flex grow flex-col gap-0.5">
                                <span className="font-medium">
                                    {d.name}
                                    {d.revisionNumber !== null && <span className="font-normal text-muted-foreground"> · редакция {d.revisionNumber}</span>}
                                </span>
                                <span className="text-xs text-muted-foreground">
                                    {d.reason ?? (d.template ? `Шаблон «${d.template.name}» · действует с ${formatDate(d.template.validFrom)}${d.template.allProducts ? " · для всех продуктов" : ""}` : EMPTY)}
                                </span>
                            </div>
                            <Button
                                size="sm"
                                disabled={disabled}
                                aria-label={`Сформировать: ${d.name}`}
                                onClick={() =>
                                    print.mutate({ id: contractId, data: { type: d.type } }, {
                                        onSuccess: (printed) =>
                                            toast.success(`${printed.name} сформирован`, { action: { label: "Скачать", onClick: () => void save(contractId, printed, toast) } }),
                                    })
                                }
                            >
                                docx
                            </Button>
                        </div>
                    );
                })}
                <span className="text-xs leading-normal text-muted-foreground">
                    Документ собирается из редакции договора, поэтому его содержимое не зависит от текущих карточек клиента и справочников.
                </span>
            </div>
            <div className="flex min-w-0 grow flex-col gap-3">
                <h2 className="text-[15px] font-semibold">Сформированные документы</h2>
                {documents.data && documents.data.printed.length === 0 ? (
                    <EmptyState title="Документы ещё не формировались" />
                ) : (
                    <Table aria-label="Сформированные документы">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Документ</TableHead>
                                <TableHead className="w-24">Редакция</TableHead>
                                <TableHead className="w-40">Когда</TableHead>
                                <TableHead>Кто</TableHead>
                                <TableHead className="w-28" />
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {documents.data?.printed.map((d) => (
                                <TableRow key={d.id}>
                                    <TableCell className="font-medium">
                                        {d.name}
                                        <div className="text-xs font-normal text-muted-foreground">
                                            {d.templateName}
                                            {d.masked && " · с маскированием"}
                                        </div>
                                    </TableCell>
                                    <TableCell className="tabular">{d.revisionNumber}</TableCell>
                                    <TableCell className="tabular">{formatMoment(d.printedAt)}</TableCell>
                                    <TableCell>{d.printedByName ?? EMPTY}</TableCell>
                                    <TableCell className="text-right">
                                        <Button variant="ghost" size="sm" onClick={() => void save(contractId, d, toast)}>
                                            DOCX
                                        </Button>
                                        <Button variant="ghost" size="sm" onClick={() => void save(contractId, d, toast, "pdf")}>
                                            PDF
                                        </Button>
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                )}
            </div>
        </div>
    );
}
