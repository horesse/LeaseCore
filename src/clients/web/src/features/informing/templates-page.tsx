import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Download, MoreHorizontal, Trash2, Upload } from "lucide-react";
import { toast } from "sonner";
import { download } from "@/api/client";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { Modal } from "@/components/common/modal";
import { Box, PageBody, PageHeader } from "@/components/common/page-header";
import { SearchInput } from "@/components/common/search-input";
import { Badge } from "@/components/common/detail-ui";
import { EMPTY, formatMoment } from "@/lib/format";
import { getTemplateDownloadFileUrl, useTemplateList, useTemplateListFiles } from "@/api/generated/informing/informing";
import type { TemplateRow } from "@/api/generated/model";
import { useFileMutations, useTemplateMutations } from "./api";
import { formatSize } from "./layout";
import { useCanManageInforming } from "./subscriptions-page";

export interface TemplatesSearch {
    q?: string;
    used?: boolean;
}

/**
 * Design I3 «Шаблоны писем»: the templates with their subject, what the subscriptions attach to them and who sends them;
 * the files letters attach as they are under the table.
 */
export function InformingTemplatesPage() {
    const search = useSearch({ strict: false }) as TemplatesSearch;
    const navigate = useNavigate();
    const templates = useTemplateList();
    const files = useTemplateListFiles();
    const { upload, remove } = useFileMutations();
    const canManage = useCanManageInforming();
    const input = React.useRef<HTMLInputElement>(null);
    const [deleting, setDeleting] = React.useState<TemplateRow | null>(null);
    const go = (patch: Partial<TemplatesSearch>) => void navigate({ to: "/informing/templates", search: { ...search, ...patch } });
    const q = search.q?.trim().toLowerCase() ?? "";
    const rows = (templates.data ?? []).filter(
        (t) => (!q || t.name.toLowerCase().includes(q) || t.subject.toLowerCase().includes(q)) && (search.used === undefined || (t.usedBy > 0) === search.used),
    );

    return (
        <PageBody>
            <PageHeader
                crumbs={[{ label: "Информирование", to: "/informing" }, { label: "Шаблоны писем" }]}
                title="Шаблоны писем"
                actions={
                    canManage && (
                        <Button asChild>
                            <Link to="/informing/templates/new">Новый шаблон</Link>
                        </Button>
                    )
                }
            />
            <div className="flex flex-wrap items-center gap-2">
                <SearchInput aria-label="Поиск шаблона" placeholder="Название или тема письма" className="w-[340px]" defaultValue={search.q ?? ""} onChange={(e) => go({ q: e.target.value || undefined })} />
                <FilterChip label="Используется" value={search.used === undefined ? null : search.used ? "да" : "нет"} onClear={() => go({ used: undefined })}>
                    {(done) => (
                        <>
                            <FilterOption selected={search.used === true} onSelect={() => (go({ used: true }), done())}>
                                В подписках
                            </FilterOption>
                            <FilterOption selected={search.used === false} onSelect={() => (go({ used: false }), done())}>
                                Ни в одной подписке
                            </FilterOption>
                        </>
                    )}
                </FilterChip>
            </div>
            <ErrorBanner error={templates.error ?? files.error} />
            {templates.isLoading ? (
                <Skeleton className="h-40" />
            ) : rows.length === 0 ? (
                <EmptyState title={templates.data?.length ? "Ничего не нашлось" : "Шаблонов пока нет"}>
                    {!templates.data?.length && canManage && <span>Создайте шаблон: подписка без шаблона письмо не отправит.</span>}
                </EmptyState>
            ) : (
                <Box className="overflow-x-auto">
                    <Table aria-label="Шаблоны писем">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Шаблон</TableHead>
                                <TableHead>Тема письма</TableHead>
                                <TableHead>Вложения</TableHead>
                                <TableHead>Подписки</TableHead>
                                <TableHead>Изменён</TableHead>
                                <TableHead className="w-12" />
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rows.map((t) => (
                                <TableRow key={t.id} data-testid="template-row">
                                    <TableCell className="font-medium">
                                        <Link to="/informing/templates/$templateId" params={{ templateId: String(t.id) }} className="hover:underline">
                                            {t.name}
                                        </Link>
                                    </TableCell>
                                    <TableCell className="max-w-72 truncate text-zinc-600">{t.subject}</TableCell>
                                    <TableCell className="text-zinc-600">{t.attachments?.length ? t.attachments.join(", ") : EMPTY}</TableCell>
                                    <TableCell>
                                        {t.subscriptions?.length ? (
                                            <span className="flex flex-wrap gap-1">
                                                {t.subscriptions.map((s) => (
                                                    <Badge key={s}>{s}</Badge>
                                                ))}
                                            </span>
                                        ) : (
                                            <span className="text-muted-foreground">не используется</span>
                                        )}
                                    </TableCell>
                                    <TableCell className="text-zinc-600">
                                        {formatMoment(t.updatedAt)}
                                        {t.updatedByName && <div className="text-xs text-muted-foreground">{t.updatedByName}</div>}
                                    </TableCell>
                                    <TableCell className="text-right">
                                        <DropdownMenu>
                                            <DropdownMenuTrigger asChild>
                                                <Button variant="ghost" size="icon" aria-label={`Действия с шаблоном ${t.name}`}>
                                                    <MoreHorizontal aria-hidden />
                                                </Button>
                                            </DropdownMenuTrigger>
                                            <DropdownMenuContent align="end">
                                                <DropdownMenuItem asChild>
                                                    <Link to="/informing/templates/$templateId" params={{ templateId: String(t.id) }}>
                                                        Открыть
                                                    </Link>
                                                </DropdownMenuItem>
                                                {canManage && (
                                                    <DropdownMenuItem disabled={t.usedBy > 0} onSelect={() => setDeleting(t)}>
                                                        {t.usedBy > 0 ? "Удалить нельзя: есть подписки" : "Удалить"}
                                                    </DropdownMenuItem>
                                                )}
                                            </DropdownMenuContent>
                                        </DropdownMenu>
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                </Box>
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
                <Box className="overflow-x-auto">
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
                                <TableCell className="text-[13px]">{f.usedBy ? <Badge>{f.usedBy}</Badge> : "—"}</TableCell>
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
                </Box>
            ) : (
                !files.isLoading && <p className="text-[13px] text-muted-foreground">Файлов нет.</p>
            )}
            <DeleteTemplate template={deleting} onClose={() => setDeleting(null)} />
        </PageBody>
    );
}

function DeleteTemplate({ template, onClose }: { template: TemplateRow | null; onClose: () => void }) {
    const { remove } = useTemplateMutations();
    return (
        <Modal
            open={!!template}
            onClose={onClose}
            size="confirm"
            title={`Удалить шаблон «${template?.name ?? ""}»?`}
            description="Шаблоном не пользуется ни одна подписка. Отправленные письма в журнале останутся как были."
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button variant="destructive" pending={remove.isPending} onClick={() => remove.mutate({ id: template!.id }, { onSuccess: () => (toast.success("Шаблон удалён"), onClose()) })}>
                        Удалить
                    </Button>
                </>
            }
        >
            <ErrorBanner error={remove.error} />
        </Modal>
    );
}
