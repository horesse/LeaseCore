import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Download, Plus, Trash2, Upload } from "lucide-react";
import { toast } from "sonner";
import { download } from "@/api/client";
import { getTemplateDownloadFileUrl, useTemplateList, useTemplateListFiles } from "@/api/generated/informing/informing";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { formatMoment } from "@/lib/format";
import { useFileMutations } from "./api";
import { formatSize, InformingHeader } from "./layout";
import { useCanManageInforming } from "./subscriptions-page";

/** Informing → Шаблоны писем: the templates and the files letters attach as they are. */
export function InformingTemplatesPage() {
    const templates = useTemplateList();
    const files = useTemplateListFiles();
    const { upload, remove } = useFileMutations();
    const canManage = useCanManageInforming();
    const navigate = useNavigate();
    const input = React.useRef<HTMLInputElement>(null);

    return (
        <>
            <InformingHeader crumbs={[{ label: "Шаблоны писем" }]} title="Шаблоны писем" note="Тема и текст письма с тегами из данных договора, клиента и события">
                {canManage && (
                    <Button asChild>
                        <Link to="/informing/templates/new">
                            <Plus aria-hidden /> Новый шаблон
                        </Link>
                    </Button>
                )}
            </InformingHeader>
            <div className="flex flex-col gap-4 px-6 pt-5 pb-6">
                <ErrorBanner error={templates.error ?? files.error} />
                {templates.isLoading ? (
                    <Skeleton className="h-32" />
                ) : !templates.data?.length ? (
                    <EmptyState title="Шаблонов пока нет">{canManage && <span>Создайте шаблон: подписка без шаблона письмо не отправит.</span>}</EmptyState>
                ) : (
                    <Table aria-label="Шаблоны писем">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Шаблон</TableHead>
                                <TableHead>Тема</TableHead>
                                <TableHead className="w-32">Теги</TableHead>
                                <TableHead className="w-32">Подписки</TableHead>
                                <TableHead className="w-48">Изменён</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {templates.data.map((t) => (
                                <TableRow key={t.id} className="cursor-pointer" onClick={() => void navigate({ to: "/informing/templates/$templateId", params: { templateId: String(t.id) } })}>
                                    <TableCell className="font-medium">
                                        <Link to="/informing/templates/$templateId" params={{ templateId: String(t.id) }} className="hover:underline" onClick={(e) => e.stopPropagation()}>
                                            {t.name}
                                        </Link>
                                    </TableCell>
                                    <TableCell className="text-[13px]">{t.subject}</TableCell>
                                    <TableCell className="text-[13px] tabular">{t.tags.length}</TableCell>
                                    <TableCell className="text-[13px] tabular">{t.usedBy || "—"}</TableCell>
                                    <TableCell className="text-[13px] text-muted-foreground">
                                        {formatMoment(t.updatedAt)}
                                        {t.updatedByName && <div>{t.updatedByName}</div>}
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                )}

                <div className="mt-4 flex items-end justify-between">
                    <div>
                        <h2 className="text-[15px] font-semibold">Файлы для вложений</h2>
                        <p className="text-[13px] text-muted-foreground">Загружаются один раз и прикладываются к письмам как есть: реквизиты для оплаты, памятка клиенту.</p>
                    </div>
                    {canManage && (
                        <>
                            <Button variant="outline" pending={upload.isPending} onClick={() => input.current?.click()}>
                                <Upload aria-hidden /> Загрузить файл
                            </Button>
                            <input
                                ref={input}
                                type="file"
                                className="hidden"
                                aria-label="Файл для вложений"
                                accept=".pdf,.docx,.xlsx,.jpg,.jpeg,.png"
                                onChange={(e) => {
                                    const file = e.target.files?.[0];
                                    e.target.value = "";
                                    if (file) upload.mutate(file, { onSuccess: (f) => toast.success(`Файл «${f.name}» загружен`) });
                                }}
                            />
                        </>
                    )}
                </div>
                <ErrorBanner error={upload.error ?? remove.error} />
                {files.data && files.data.length > 0 ? (
                    <Table aria-label="Файлы для вложений">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Файл</TableHead>
                                <TableHead className="w-24">Размер</TableHead>
                                <TableHead className="w-32">Подписки</TableHead>
                                <TableHead className="w-48">Загружен</TableHead>
                                <TableHead className="w-24" />
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {files.data.map((f) => (
                                <TableRow key={f.id}>
                                    <TableCell className="text-[13px]">{f.name}</TableCell>
                                    <TableCell className="text-[13px] tabular">{formatSize(f.size)}</TableCell>
                                    <TableCell className="text-[13px]">{f.usedBy ? <Badge variant="outline">{f.usedBy}</Badge> : "—"}</TableCell>
                                    <TableCell className="text-[13px] text-muted-foreground">
                                        {formatMoment(f.uploadedAt)}
                                        {f.uploadedByName && <div>{f.uploadedByName}</div>}
                                    </TableCell>
                                    <TableCell className="text-right">
                                        <Button variant="ghost" size="icon" aria-label={`Скачать ${f.name}`} onClick={() => void download(getTemplateDownloadFileUrl(f.id), f.name)}>
                                            <Download aria-hidden />
                                        </Button>
                                        {canManage && (
                                            <Button variant="ghost" size="icon" aria-label={`Удалить ${f.name}`} disabled={f.usedBy > 0} onClick={() => remove.mutate({ id: f.id })}>
                                                <Trash2 aria-hidden />
                                            </Button>
                                        )}
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                ) : (
                    !files.isLoading && <p className="text-[13px] text-muted-foreground">Файлов нет.</p>
                )}
            </div>
        </>
    );
}
