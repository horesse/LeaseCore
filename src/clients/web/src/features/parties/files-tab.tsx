import * as React from "react";
import { useMutation } from "@tanstack/react-query";
import { Trash2, Upload } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError, download, upload } from "@/api/client";
import { getPartyFileDownloadUrl, getPartyFileUploadUrl, usePartyFileDelete, usePartyFileList } from "@/api/generated/parties/parties";
import type { PartyDto, PartyFileDto } from "@/api/generated/model";
import { apiKey, useInvalidate } from "@/api/query";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { ErrorBanner } from "@/components/common/error-banner";
import { Box } from "@/components/common/page-header";
import { formatMoment } from "@/lib/format";
import { formatSize } from "@/features/informing/layout";

const kindLabels: Record<PartyFileDto["kind"], string> = { Pdf: "PDF", Jpeg: "JPG", Png: "PNG", Docx: "DOCX", Xlsx: "XLSX" };

/** What the party's files take: the hint under the upload button and the file picker agree with the server. */
export const partyFileAccept = ".pdf,.jpg,.jpeg,.png,.docx,.xlsx";

/** CMN-2: a file uploaded to the party (a scan of a power of attorney, an agreement); the list is refreshed after it. */
export function usePartyFileUpload(partyId: number) {
    const invalidate = useInvalidate();
    const mutation = useMutation({
        mutationFn: (file: File) => upload<PartyFileDto>(getPartyFileUploadUrl(partyId), file),
        onSuccess: () => invalidate(apiKey`/api/parties/${partyId}/files`),
    });
    return { upload: mutation.mutateAsync, pending: mutation.isPending, error: mutation.error };
}

/** The party's files: scans of powers of attorney, agreements and the like, kept with the party rather than a deal. */
export function PartyFilesTab({ party }: { party: PartyDto }) {
    const toast = useToast();
    const files = usePartyFileList(party.id);
    const invalidate = useInvalidate();
    const remove = usePartyFileDelete({ mutation: { onSuccess: () => invalidate(apiKey`/api/parties/${party.id}/files`) } });
    const { upload: send, pending, error } = usePartyFileUpload(party.id);
    const input = React.useRef<HTMLInputElement>(null);
    // ORG-20: uploading and deleting go with editing the party.
    const canEdit = party.actions.includes("Edit");

    const onFile = async (e: React.ChangeEvent<HTMLInputElement>) => {
        const file = e.target.files?.[0];
        e.target.value = "";
        if (!file) return;
        try {
            const saved = await send(file);
            toast.success(`Файл «${saved.name}» загружен`);
        } catch {
            // The banner over the table shows the reason.
        }
    };

    const onDelete = (file: PartyFileDto) => {
        if (!window.confirm(`Удалить файл «${file.name}»?`)) return;
        remove.mutate({ id: party.id, fileId: file.id }, { onSuccess: () => toast.success(`Файл «${file.name}» удалён`) });
    };

    const onDownload = (file: PartyFileDto) =>
        void download(getPartyFileDownloadUrl(party.id, file.id), file.name).catch((e: unknown) =>
            toast.error(e instanceof ApiError ? e.summary : "Не удалось скачать файл"),
        );

    return (
        <div className="flex flex-col gap-3">
            <div className="flex items-center justify-between gap-3">
                <p className="text-[13px] text-muted-foreground">PDF, JPG, PNG, DOCX, XLSX до 20 МБ.</p>
                {canEdit && (
                    <>
                        <input ref={input} type="file" accept={partyFileAccept} className="hidden" aria-label="Файл лица" onChange={(e) => void onFile(e)} />
                        <Button variant="outline" size="sm" pending={pending} onClick={() => input.current?.click()}>
                            <Upload aria-hidden /> Загрузить файл
                        </Button>
                    </>
                )}
            </div>
            <ErrorBanner error={error ?? remove.error ?? files.error} />
            {files.isLoading ? (
                <Skeleton className="h-32" />
            ) : !files.data || files.data.length === 0 ? (
                <div className="border bg-card px-8 py-8 text-center text-[13px] text-muted-foreground">Файлов пока нет.</div>
            ) : (
                <Box>
                    <Table aria-label="Файлы лица">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Имя</TableHead>
                                <TableHead className="w-[140px]">Тип</TableHead>
                                <TableHead className="w-[280px]">Загружен</TableHead>
                                {canEdit && <TableHead className="w-[52px]" />}
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {files.data.map((f) => (
                                <TableRow key={f.id} className="h-[50px]">
                                    <TableCell className="max-w-0">
                                        <button type="button" className="block max-w-full truncate text-left font-medium hover:underline" onClick={() => onDownload(f)}>
                                            {f.name}
                                        </button>
                                    </TableCell>
                                    <TableCell className="whitespace-nowrap text-zinc-600">
                                        {kindLabels[f.kind]} · <span className="tabular">{formatSize(f.size)}</span>
                                    </TableCell>
                                    <TableCell className="whitespace-nowrap text-zinc-600">
                                        <span className="tabular">{formatMoment(f.uploadedAt).slice(0, 10)}</span>
                                        {f.uploadedByName && <> · {f.uploadedByName}</>}
                                    </TableCell>
                                    {canEdit && (
                                        <TableCell className="text-right">
                                            <Button
                                                variant="ghost"
                                                size="icon"
                                                aria-label={`Удалить файл ${f.name}`}
                                                disabled={remove.isPending}
                                                onClick={() => onDelete(f)}
                                            >
                                                <Trash2 aria-hidden />
                                            </Button>
                                        </TableCell>
                                    )}
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                </Box>
            )}
        </div>
    );
}
