import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { AlertCircle, Check, FileText } from "lucide-react";
import { toast } from "sonner";
import { ApiError, download } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Sheet, SheetBody, SheetContent, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { EMPTY, formatDate, today } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { useProducts } from "@/features/products/api";
import {
    checkTemplate,
    documentTypeLabels,
    formatSize,
    useDocumentTemplates,
    useUpdateTemplate,
    useUploadTemplate,
} from "./api";
import type { DocumentTemplateDto as DocumentTemplate, DocumentType, TemplateCheckDto as TemplateCheck } from "@/api/generated/model";

export interface TemplatesFilter {
    type?: DocumentType;
    product?: number;
}

const period = (t: DocumentTemplate) => (t.validTo ? `${formatDate(t.validFrom)} – ${formatDate(addDays(t.validTo, -1))}` : `с ${formatDate(t.validFrom)}`);

function addDays(iso: string, days: number) {
    const date = new Date(`${iso}T00:00:00Z`);
    date.setUTCDate(date.getUTCDate() + days);
    return date.toISOString().slice(0, 10);
}

/** DOC-1: print templates by document type and product, with their periods; a new template closes the previous one. */
export function TemplatesPage() {
    const search = useSearch({ from: "/catalog/templates" }) as TemplatesFilter;
    const navigate = useNavigate();
    const { has } = useSession();
    const canEdit = has(Permissions.ProductWrite);
    const products = useProducts();
    const templates = useDocumentTemplates(search);
    const [uploading, setUploading] = React.useState(false);
    const [editing, setEditing] = React.useState<DocumentTemplate | null>(null);
    const setSearch = (patch: Partial<TemplatesFilter>) => void navigate({ to: ".", search: ((s: TemplatesFilter) => ({ ...s, ...patch })) as never, replace: true });

    return (
        <>
            <Breadcrumbs items={[{ label: "Каталог" }, { label: "Шаблоны документов" }]} />
            <PageTitle title="Шаблоны документов">
                {canEdit && <Button onClick={() => setUploading(true)}>Загрузить шаблон</Button>}
            </PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <ErrorBanner error={templates.error} />
                <Table>
                    <TableHeader>
                        <TableRow>
                            <TableHead>Шаблон</TableHead>
                            <TableHead className="w-52">Документ</TableHead>
                            <TableHead className="w-64">Продукт</TableHead>
                            <TableHead className="w-60">Действует</TableHead>
                            <TableHead className="w-32">Партнёрам</TableHead>
                            <TableHead className="w-28">Тегов</TableHead>
                            <TableHead className="w-28" />
                        </TableRow>
                        <TableRow className="bg-background">
                            <TableHead className="py-1.5" />
                            <TableHead className="py-1.5">
                                <NativeSelect aria-label="Фильтр: документ" dense value={search.type ?? ""} onChange={(e) => setSearch({ type: (e.target.value || undefined) as DocumentType | undefined })}>
                                    <option value="">Все</option>
                                    {Object.entries(documentTypeLabels).map(([k, label]) => (
                                        <option key={k} value={k}>
                                            {label}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </TableHead>
                            <TableHead className="py-1.5">
                                <NativeSelect
                                    aria-label="Фильтр: продукт"
                                    dense
                                    value={search.product ? String(search.product) : ""}
                                    onChange={(e) => setSearch({ product: e.target.value ? Number(e.target.value) : undefined })}
                                >
                                    <option value="">Все</option>
                                    {(products.data ?? []).map((p) => (
                                        <option key={p.id} value={p.id}>
                                            {p.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </TableHead>
                            <TableHead className="py-1.5" colSpan={4} />
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {templates.isLoading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={7}>
                                          <Skeleton className="h-5" />
                                      </TableCell>
                                  </TableRow>
                              ))
                            : templates.data?.map((t) => (
                                  <TableRow key={t.id} className={canEdit ? "cursor-pointer hover:bg-zinc-50" : undefined} onClick={() => canEdit && setEditing(t)}>
                                      <TableCell className="font-medium">
                                          {t.name}
                                          <div className="text-xs font-normal text-muted-foreground">{t.fileName}</div>
                                      </TableCell>
                                      <TableCell>{documentTypeLabels[t.type]}</TableCell>
                                      <TableCell className="text-zinc-700">{t.productName ?? "Все продукты"}</TableCell>
                                      <TableCell className="tabular">
                                          <span className="flex items-center gap-2">
                                              {period(t)}
                                              {t.inForce && <Badge variant="success">действует</Badge>}
                                          </span>
                                      </TableCell>
                                      <TableCell>{t.forPartner ? "Да" : EMPTY}</TableCell>
                                      <TableCell className="tabular">{t.tags.length}</TableCell>
                                      <TableCell className="text-right">
                                          <Button
                                              variant="ghost"
                                              size="sm"
                                              onClick={(e) => {
                                                  e.stopPropagation();
                                                  void download(`/api/document-templates/${t.id}/file`, t.fileName).catch((error: unknown) =>
                                                      toast.error(error instanceof ApiError ? error.summary : "Не удалось скачать файл."),
                                                  );
                                              }}
                                          >
                                              Скачать
                                          </Button>
                                      </TableCell>
                                  </TableRow>
                              ))}
                    </TableBody>
                </Table>
                {templates.data && templates.data.length === 0 && (
                    <EmptyState title={search.type || search.product ? "Ничего не нашлось" : "Шаблонов пока нет"}>
                        <span>Шаблон — это файл docx с тегами вида {"{{contract.number}}"}. Каталог тегов показывается при загрузке.</span>
                    </EmptyState>
                )}
            </div>
            <UploadSheet open={uploading} onClose={() => setUploading(false)} />
            <EditSheet template={editing} onClose={() => setEditing(null)} />
        </>
    );
}

/** DOC-3: the file is checked as soon as it is picked; saving is possible only when every tag is known and placed right. */
function UploadSheet({ open, onClose }: { open: boolean; onClose: () => void }) {
    const products = useProducts();
    const templates = useDocumentTemplates({});
    const uploadTemplate = useUploadTemplate();
    const [file, setFile] = React.useState<File | null>(null);
    const [type, setType] = React.useState<DocumentType>("Contract");
    const [productId, setProductId] = React.useState<number | null>(null);
    const [validFrom, setValidFrom] = React.useState<string | null>(today());
    const [name, setName] = React.useState("");
    const [forPartner, setForPartner] = React.useState(false);
    const [check, setCheck] = React.useState<TemplateCheck | null>(null);
    const [checking, setChecking] = React.useState(false);
    const [error, setError] = React.useState<unknown>(null);
    const input = React.useRef<HTMLInputElement>(null);

    React.useEffect(() => {
        if (!open) {
            setFile(null);
            setCheck(null);
            setName("");
            setError(null);
            setForPartner(false);
        }
    }, [open]);

    // The catalog depends on the document type, so the check runs again when it changes.
    React.useEffect(() => {
        if (!file) return;
        let current = true;
        setChecking(true);
        setError(null);
        checkTemplate(type, file)
            .then((result) => current && setCheck(result))
            .catch((e: unknown) => current && (setCheck(null), setError(e)))
            .finally(() => current && setChecking(false));
        return () => {
            current = false;
        };
    }, [file, type]);

    const previous = templates.data?.find((t) => t.type === type && t.productId === productId && (t.validTo === null || (validFrom !== null && t.validTo > validFrom)) && validFrom !== null && t.validFrom < validFrom);
    const known = check?.tags.filter((t) => t.known).length ?? 0;
    const canSave = !!file && !!check && check.problems.length === 0 && !!validFrom && name.trim().length > 0 && !uploadTemplate.isPending;

    const save = () => {
        if (!file || !validFrom) return;
        uploadTemplate.mutate(
            { name: name.trim(), type, productId, validFrom, forPartner, file },
            {
                onSuccess: (t) => {
                    toast.success(`Шаблон «${t.name}» загружен`);
                    onClose();
                },
                onError: setError,
            },
        );
    };

    return (
        <Sheet open={open} onOpenChange={(o) => !o && onClose()}>
            <SheetContent width={560} aria-describedby={undefined}>
                <SheetHeader>
                    <SheetTitle>Новый шаблон</SheetTitle>
                </SheetHeader>
                <SheetBody>
                    <ErrorBanner error={error} />
                    <input
                        ref={input}
                        type="file"
                        accept=".docx"
                        className="hidden"
                        data-testid="template-file"
                        onChange={(e) => {
                            const picked = e.target.files?.[0] ?? null;
                            e.target.value = "";
                            if (!picked) return;
                            setFile(picked);
                            if (!name) setName(picked.name.replace(/\.docx$/i, ""));
                        }}
                    />
                    {file ? (
                        <div className="flex items-center gap-3 rounded-lg border px-3.5 py-3">
                            <FileText className="size-6 text-muted-foreground" aria-hidden />
                            <div className="flex grow flex-col">
                                <span className="font-medium">{file.name}</span>
                                <span className="text-xs text-muted-foreground">
                                    {formatSize(file.size)}
                                    {check && ` · ${check.tags.length} ${plural(check.tags.length, "тег", "тега", "тегов")}`}
                                </span>
                            </div>
                            <Button variant="ghost" size="sm" onClick={() => input.current?.click()}>
                                Заменить
                            </Button>
                        </div>
                    ) : (
                        <Button variant="outline" onClick={() => input.current?.click()}>
                            Выбрать файл docx
                        </Button>
                    )}
                    <div className="grid grid-cols-2 gap-3">
                        <Field label="Документ" htmlFor="template-type">
                            <NativeSelect id="template-type" value={type} onChange={(e) => setType(e.target.value as DocumentType)}>
                                {Object.entries(documentTypeLabels).map(([k, label]) => (
                                    <option key={k} value={k}>
                                        {label}
                                    </option>
                                ))}
                            </NativeSelect>
                        </Field>
                        <Field label="Продукт" htmlFor="template-product">
                            <NativeSelect id="template-product" value={productId ? String(productId) : ""} onChange={(e) => setProductId(e.target.value ? Number(e.target.value) : null)}>
                                <option value="">Все продукты</option>
                                {(products.data ?? []).map((p) => (
                                    <option key={p.id} value={p.id}>
                                        {p.name}
                                    </option>
                                ))}
                            </NativeSelect>
                        </Field>
                        <Field label="Действует с" htmlFor="template-from">
                            <DateInput id="template-from" value={validFrom ?? undefined} onValueChange={setValidFrom} />
                        </Field>
                        <div className="flex items-end pb-2 text-xs text-muted-foreground">
                            {previous && validFrom ? `«${previous.name}» закроется ${formatDate(addDays(validFrom, -1))}` : null}
                        </div>
                    </div>
                    <Field label="Название" htmlFor="template-name">
                        <Input id="template-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={200} />
                    </Field>
                    <label className="flex items-start gap-2.5 text-sm">
                        <Checkbox className="mt-0.5" checked={forPartner} onCheckedChange={(v) => setForPartner(v === true)} />
                        <span>
                            Утверждён для партнёров
                            <span className="block text-xs text-muted-foreground">Партнёры печатают только такие шаблоны, с маскированием чувствительных данных.</span>
                        </span>
                    </label>
                    {checking && <Skeleton className="h-24" />}
                    {check && !checking && (
                        <div className="flex flex-col gap-2" data-testid="template-check">
                            <h3 className="text-sm font-semibold">
                                Проверка тегов · {known} из {check.tags.length} найдены
                            </h3>
                            {check.problems.length > 0 && (
                                <div className="flex flex-col gap-1.5 rounded-lg border border-red-200 bg-red-50 px-3 py-2.5 text-[13px] text-red-800" role="alert">
                                    {check.problems.map((p, i) => (
                                        <div key={i} className="flex gap-2">
                                            <AlertCircle className="mt-0.5 size-3.5 shrink-0" aria-hidden />
                                            <span>
                                                {p.message}
                                                {p.suggestion && (
                                                    <span className="block text-red-900">
                                                        Возможно, вы имели в виду <span className="font-mono">{`{{${p.suggestion}}}`}</span>
                                                    </span>
                                                )}
                                            </span>
                                        </div>
                                    ))}
                                </div>
                            )}
                            <div className="max-h-72 overflow-auto rounded-lg border">
                                {check.tags.map((t) => (
                                    <div key={t.code} className="flex h-[34px] items-center gap-2.5 border-b border-zinc-100 px-3 text-[13px] last:border-b-0">
                                        {t.known ? <Check className="size-3.5 text-green-600" aria-label="найден" /> : <AlertCircle className="size-3.5 text-red-600" aria-label="не найден" />}
                                        <span className="grow font-mono">{`{{${t.code}}}`}</span>
                                        <span className="truncate text-xs text-muted-foreground">{t.name ?? t.where}</span>
                                    </div>
                                ))}
                            </div>
                            {check.problems.length > 0 && <span className="text-xs text-muted-foreground">Сохранить шаблон с ошибками в тегах нельзя: исправьте файл и загрузите его снова.</span>}
                        </div>
                    )}
                </SheetBody>
                <SheetFooter>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button onClick={save} disabled={!canSave}>
                        Сохранить
                    </Button>
                </SheetFooter>
            </SheetContent>
        </Sheet>
    );
}

/** A template's file and period never change; its name and partner approval do. */
function EditSheet({ template, onClose }: { template: DocumentTemplate | null; onClose: () => void }) {
    const update = useUpdateTemplate();
    const [name, setName] = React.useState("");
    const [forPartner, setForPartner] = React.useState(false);
    React.useEffect(() => {
        if (template) {
            setName(template.name);
            setForPartner(template.forPartner);
        }
    }, [template]);

    return (
        <Sheet open={template !== null} onOpenChange={(o) => !o && onClose()}>
            <SheetContent width={520} aria-describedby={undefined}>
                <SheetHeader>
                    <SheetTitle>{template?.name}</SheetTitle>
                </SheetHeader>
                <SheetBody>
                    <ErrorBanner error={update.error} />
                    {template && (
                        <div className="grid grid-cols-2 gap-y-2 text-[13px]">
                            <span className="text-muted-foreground">Документ</span>
                            <span>{documentTypeLabels[template.type]}</span>
                            <span className="text-muted-foreground">Продукт</span>
                            <span>{template.productName ?? "Все продукты"}</span>
                            <span className="text-muted-foreground">Действует</span>
                            <span>{period(template)}</span>
                            <span className="text-muted-foreground">Загружен</span>
                            <span>{template.uploadedByName ?? EMPTY}</span>
                        </div>
                    )}
                    <Field label="Название" htmlFor="template-edit-name">
                        <Input id="template-edit-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={200} />
                    </Field>
                    <label className="flex items-center gap-2.5 text-sm">
                        <Checkbox checked={forPartner} onCheckedChange={(v) => setForPartner(v === true)} />
                        Утверждён для партнёров
                    </label>
                    {template && (
                        <div className="flex flex-wrap gap-1.5">
                            {template.tags.map((t) => (
                                <span key={t} className="rounded bg-zinc-100 px-1.5 py-0.5 font-mono text-xs">
                                    {t}
                                </span>
                            ))}
                        </div>
                    )}
                </SheetBody>
                <SheetFooter>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button
                        disabled={!template || !name.trim() || update.isPending}
                        onClick={() => template && update.mutate({ id: template.id, data: { name: name.trim(), forPartner } }, { onSuccess: onClose })}
                    >
                        Сохранить
                    </Button>
                </SheetFooter>
            </SheetContent>
        </Sheet>
    );
}

function plural(n: number, one: string, few: string, many: string) {
    const mod10 = n % 10;
    const mod100 = n % 100;
    if (mod10 === 1 && mod100 !== 11) return one;
    if (mod10 >= 2 && mod10 <= 4 && (mod100 < 10 || mod100 >= 20)) return few;
    return many;
}
