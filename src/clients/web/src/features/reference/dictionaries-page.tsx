import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Archive, ArchiveRestore, ChevronDown, ChevronRight, Clock, Lock, MoreHorizontal, Pencil, Trash2 } from "lucide-react";
import { toast } from "sonner";
import type { DictionaryDto as Dictionary, EntryDto as DictionaryEntry } from "@/api/generated/model";
import { useDictionaryList, useDictionaryUsage } from "@/api/generated/reference-data/reference-data";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { DateInput } from "@/components/common/date-input";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { Breadcrumbs } from "@/components/common/page";
import { Pagination, paginate } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { EMPTY, formatDate, formatNumber, today } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { isActiveOn, useDictionaryMutations, useEntries, useEntryMutations } from "./api";

interface DictionarySearch {
    q?: string;
    find?: string;
    on?: string;
    all?: boolean;
    page?: number;
}

/** REF-1, REF-2: dictionaries on the left, the selected one's dated values on the right (mockup «E1: справочник»). */
export function DictionariesPage({ code }: { code?: string }) {
    const search = useSearch({ strict: false }) as DictionarySearch;
    const dictionaries = useDictionaryList();
    const selected = dictionaries.data?.find((d) => d.code === code);

    return (
        <>
            <Breadcrumbs items={[{ label: "НСИ" }, { label: "Справочники", to: "/reference/dictionaries" }, ...(selected ? [{ label: selected.name }] : [])]} />
            <div className="flex min-h-0 grow">
                <DictionaryList dictionaries={dictionaries.data} loading={dictionaries.isLoading} selected={code} q={search.q} />
                <div className="flex min-w-0 grow flex-col gap-4 px-6 py-5">
                    {dictionaries.error ? (
                        <ErrorBanner error={dictionaries.error} />
                    ) : !code ? (
                        <EmptyState title="Выберите справочник слева">Или создайте новый пользовательский справочник.</EmptyState>
                    ) : dictionaries.isLoading ? (
                        <Skeleton className="h-8 w-60" />
                    ) : !selected ? (
                        <EmptyState title={`Справочника «${code}» нет`} />
                    ) : (
                        <DictionaryEntries dictionary={selected} search={search} />
                    )}
                </div>
            </div>
        </>
    );
}

function DictionaryList({ dictionaries, loading, selected, q }: { dictionaries?: Dictionary[]; loading: boolean; selected?: string; q?: string }) {
    const navigate = useNavigate();
    const { has } = useSession();
    const [creating, setCreating] = React.useState(false);
    const term = (q ?? "").trim().toLowerCase();
    const matching = (dictionaries ?? []).filter((d) => !term || d.name.toLowerCase().includes(term) || d.code.toLowerCase().includes(term));
    const visible = matching.filter((d) => !d.isArchived);
    const archived = matching.filter((d) => d.isArchived);
    const [showArchive, setShowArchive] = React.useState(false);
    const archiveOpen = showArchive || archived.some((d) => d.code === selected);

    const item = (d: Dictionary) => (
        <Link
            key={d.id}
            to="/reference/dictionaries/$code"
            params={{ code: d.code }}
            search={{ q }}
            className={cn(
                "flex items-center justify-between rounded-md px-2 py-1.5 text-sm text-zinc-700 hover:bg-zinc-100",
                d.code === selected && "bg-zinc-100 font-medium text-foreground",
            )}
        >
            <span className="truncate">{d.name}</span>
            {d.isSystem && <Lock className="size-3.5 shrink-0 text-zinc-400" aria-label="Системный" />}
        </Link>
    );

    return (
        <aside className="flex w-[280px] shrink-0 flex-col gap-3 border-r p-4">
            <div className="flex items-center justify-between">
                <h2 className="text-[15px] font-semibold">Справочники</h2>
                {has(Permissions.ReferenceWrite) && (
                    <Button variant="outline" size="sm" onClick={() => setCreating(true)}>
                        Создать
                    </Button>
                )}
            </div>
            <SearchInput
                aria-label="Поиск справочника"
                placeholder="Название или код"
                value={q ?? ""}
                onChange={(e) =>
                    void navigate({ to: ".", search: ((s: DictionarySearch) => ({ ...s, q: e.target.value || undefined })) as never, replace: true })
                }
            />
            {loading ? (
                <div className="flex flex-col gap-2">
                    {[0, 1, 2, 3].map((i) => (
                        <Skeleton key={i} className="h-7" />
                    ))}
                </div>
            ) : (
                <div className="flex flex-col gap-0.5 overflow-auto">
                    <div className="px-2 pt-2 pb-1 text-xs font-medium text-muted-foreground">Пользовательские</div>
                    {visible.filter((d) => !d.isSystem).map(item)}
                    {visible.every((d) => d.isSystem) && <p className="px-2 py-1 text-[13px] text-muted-foreground">Пока нет</p>}
                    <div className="px-2 pt-3 pb-1 text-xs font-medium text-muted-foreground">Системные</div>
                    {visible.filter((d) => d.isSystem).map(item)}
                    {archived.length > 0 && (
                        <>
                            <button
                                type="button"
                                aria-expanded={archiveOpen}
                                onClick={() => setShowArchive(!archiveOpen)}
                                className="mt-2 flex items-center justify-between rounded-md px-2 py-1.5 text-left text-[13px] text-muted-foreground hover:bg-zinc-100"
                            >
                                <span>Архив</span>
                                <span className="tabular flex items-center gap-1">
                                    {archived.length}
                                    {archiveOpen ? <ChevronDown className="size-3.5" /> : <ChevronRight className="size-3.5" />}
                                </span>
                            </button>
                            {archiveOpen && archived.map(item)}
                        </>
                    )}
                </div>
            )}
            <CreateDictionarySheet open={creating} onOpenChange={setCreating} />
        </aside>
    );
}

function CreateDictionarySheet({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }) {
    const navigate = useNavigate();
    const { create } = useDictionaryMutations();
    const [form, setForm] = React.useState({ code: "", name: "", isHierarchical: false });
    const errors = create.error instanceof ApiError ? create.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm({ code: "", name: "", isHierarchical: false });
            create.reset();
        }
    }, [open]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        create.mutate({ data: form }, {
            onSuccess: (d) => {
                toast.success(`Справочник «${d.name}» создан`);
                onOpenChange(false);
                void navigate({ to: "/reference/dictionaries/$code", params: { code: d.code } });
            },
        });
    };

    return (
        <Sheet open={open} onOpenChange={onOpenChange}>
            <SheetContent aria-describedby={undefined}>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>Новый справочник</SheetTitle>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={create.error instanceof ApiError && create.error.status === 400 ? null : create.error} />
                        <Field label="Название" htmlFor="dict-name" error={errors.name}>
                            <Input id="dict-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} autoFocus />
                        </Field>
                        <Field label="Код" htmlFor="dict-code" hint="Латиница, по нему справочник выбирают в характеристиках" error={errors.code}>
                            <Input id="dict-code" className="font-mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} />
                        </Field>
                        <label className="flex items-center gap-2.5 text-sm">
                            <Checkbox checked={form.isHierarchical} onCheckedChange={(v) => setForm({ ...form, isHierarchical: v === true })} />
                            Иерархический: у значений бывает родитель
                        </label>
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={() => onOpenChange(false)}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={create.isPending}>
                            Создать
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

function DictionaryEntries({ dictionary, search }: { dictionary: Dictionary; search: DictionarySearch }) {
    const navigate = useNavigate();
    const { has } = useSession();
    const canEdit = has(Permissions.ReferenceWrite);
    const entries = useEntries(dictionary.code);
    const [editing, setEditing] = React.useState<DictionaryEntry | "new" | null>(null);
    const [closing, setClosing] = React.useState<DictionaryEntry | null>(null);

    const on = search.on ?? today();
    const term = (search.find ?? "").trim().toLowerCase();
    const rows = (entries.data ?? [])
        .filter((e) => search.all || isActiveOn(e, on))
        .filter((e) => !term || e.code.toLowerCase().includes(term) || e.name.toLowerCase().includes(term));
    const page = search.page ?? 1;
    const setSearch = (patch: Partial<DictionarySearch>) =>
        void navigate({ to: ".", search: ((s: DictionarySearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    return (
        <>
            <div className="flex items-start justify-between gap-4">
                <div className="flex flex-col gap-1.5">
                    <div className="flex items-center gap-2.5">
                        <h1 className="text-[22px] font-semibold tracking-tight">{dictionary.name}</h1>
                        <Badge variant="code">{dictionary.code}</Badge>
                        {dictionary.isArchived && <Badge variant="secondary">В архиве</Badge>}
                    </div>
                    {dictionary.description && <p className="text-sm text-zinc-700">{dictionary.description}</p>}
                    <p className="text-[13px] text-muted-foreground">
                        {dictionary.isSystem ? "Системный справочник" : "Пользовательский справочник"} · значения с периодом действия
                        {dictionary.isHierarchical && " · иерархический"}
                        {dictionary.isArchived && " · не предлагается для новых характеристик"}
                    </p>
                </div>
                {canEdit && (
                    <div className="flex gap-2">
                        <Button onClick={() => setEditing("new")}>Добавить значение</Button>
                        {!dictionary.isSystem && <DictionaryActions dictionary={dictionary} />}
                    </div>
                )}
            </div>

            <div className="flex items-center gap-2">
                <SearchInput
                    className="w-[280px]"
                    aria-label="Поиск значения"
                    placeholder="Код или значение"
                    value={search.find ?? ""}
                    onChange={(e) => setSearch({ find: e.target.value || undefined })}
                />
                <label className="ml-2 flex items-center gap-2 text-[13px] text-zinc-700">
                    Действуют на
                    <DateInput aria-label="Дата" className="h-8 w-[120px] text-[13px]" value={on} disabled={search.all} onValueChange={(v) => v && setSearch({ on: v })} />
                </label>
                <label className="ml-auto flex items-center gap-2 text-[13px] text-zinc-700">
                    <Checkbox checked={search.all ?? false} onCheckedChange={(v) => setSearch({ all: v === true ? true : undefined })} />
                    Показывать недействующие
                </label>
            </div>

            {entries.error ? (
                <ErrorBanner error={entries.error} />
            ) : (
                <Table>
                    <TableHeader>
                        <TableRow>
                            <TableHead className="w-40">Код</TableHead>
                            <TableHead>Значение</TableHead>
                            <TableHead className="w-32 text-right">Коэффициент</TableHead>
                            <TableHead className="w-36">Действует с</TableHead>
                            <TableHead className="w-36">Действует по</TableHead>
                            <TableHead className="w-12">
                                <span className="sr-only">Действия</span>
                            </TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {entries.isLoading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={6}>
                                          <Skeleton className="h-5" />
                                      </TableCell>
                                  </TableRow>
                              ))
                            : paginate(rows, page).map((entry) => (
                                  <TableRow key={entry.id}>
                                      <TableCell className="font-mono text-xs">{entry.code}</TableCell>
                                      <TableCell>{entry.name}</TableCell>
                                      <TableCell className="tabular text-right">{entry.value === null ? "" : formatNumber(entry.value)}</TableCell>
                                      <TableCell className="tabular text-zinc-700">{formatDate(entry.validFrom)}</TableCell>
                                      <TableCell className={cn("tabular", entry.validTo ? "text-zinc-700" : "text-zinc-400")}>
                                          {entry.validTo ? formatDate(entry.validTo) : EMPTY}
                                      </TableCell>
                                      <TableCell className="text-right">
                                          {canEdit && (
                                              <DropdownMenu>
                                                  <DropdownMenuTrigger asChild>
                                                      <Button variant="ghost" size="icon" aria-label={`Действия со значением ${entry.code}`}>
                                                          <MoreHorizontal />
                                                      </Button>
                                                  </DropdownMenuTrigger>
                                                  <DropdownMenuContent align="end">
                                                      <DropdownMenuItem onSelect={() => setEditing(entry)}>Изменить</DropdownMenuItem>
                                                      {!entry.validTo && <DropdownMenuItem onSelect={() => setClosing(entry)}>Закрыть датой</DropdownMenuItem>}
                                                  </DropdownMenuContent>
                                              </DropdownMenu>
                                          )}
                                      </TableCell>
                                  </TableRow>
                              ))}
                    </TableBody>
                </Table>
            )}
            {!entries.isLoading && rows.length === 0 && (
                <EmptyState title={term || !search.all ? "Нет значений по этим условиям" : "В справочнике пока нет значений"}>
                    {!search.all && <span>Недействующие на дату значения скрыты: включите «Показывать недействующие».</span>}
                </EmptyState>
            )}
            <Pagination
                total={rows.length}
                page={page}
                onPage={(p) => setSearch({ page: p > 1 ? p : undefined })}
                note="Удалить значение нельзя: его можно закрыть датой «Действует по»"
            />

            <EntrySheet dictionary={dictionary} entry={editing} entries={entries.data ?? []} onClose={() => setEditing(null)} />
            <CloseEntryDialog code={dictionary.code} entry={closing} onClose={() => setClosing(null)} />
        </>
    );
}

function EntrySheet({
    dictionary,
    entry,
    entries,
    onClose,
}: {
    dictionary: Dictionary;
    entry: DictionaryEntry | "new" | null;
    entries: DictionaryEntry[];
    onClose: () => void;
}) {
    const { create, update } = useEntryMutations();
    const isNew = entry === "new";
    const [form, setForm] = React.useState({ code: "", name: "", sortOrder: 0 as number | null, validFrom: today(), validTo: "", parentId: "", value: null as number | null });
    const mutation = isNew ? create : update;
    const errors = mutation.error instanceof ApiError ? mutation.error.fieldErrors : {};

    React.useEffect(() => {
        if (entry === "new") {
            const next = Math.max(0, ...entries.map((e) => e.sortOrder)) + 10;
            setForm({ code: "", name: "", sortOrder: next, validFrom: today(), validTo: "", parentId: "", value: null });
        } else if (entry) {
            setForm({
                code: entry.code,
                name: entry.name,
                sortOrder: entry.sortOrder,
                validFrom: entry.validFrom,
                validTo: entry.validTo ?? "",
                parentId: entry.parentId ? String(entry.parentId) : "",
                value: entry.value,
            });
        }
        create.reset();
        update.reset();
    }, [entry]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        const done = { onSuccess: () => (toast.success(isNew ? `Значение «${form.name}» добавлено` : "Значение сохранено"), onClose()) };
        if (isNew) {
            create.mutate(
                {
                    code: dictionary.code,
                    data: {
                        code: form.code,
                        name: form.name,
                        sortOrder: form.sortOrder ?? 0,
                        validFrom: form.validFrom,
                        validTo: form.validTo || null,
                        parentId: form.parentId ? Number(form.parentId) : null,
                        value: form.value,
                    },
                },
                done,
            );
        } else if (entry) {
            update.mutate({ code: dictionary.code, id: entry.id, data: { name: form.name, sortOrder: form.sortOrder ?? 0, value: form.value } }, done);
        }
    };

    return (
        <Sheet open={entry !== null} onOpenChange={(open) => !open && onClose()}>
            <SheetContent>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        {!isNew && entry && <div className="font-mono text-xs text-muted-foreground">{entry.code}</div>}
                        <SheetTitle>{isNew ? "Новое значение" : form.name || "Значение"}</SheetTitle>
                        <SheetDescription>Справочник «{dictionary.name}»</SheetDescription>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={mutation.error instanceof ApiError && mutation.error.status === 400 ? null : mutation.error} />
                        <div className="grid grid-cols-2 gap-4">
                            <Field label="Код" htmlFor="entry-code" error={errors.code}>
                                <Input
                                    id="entry-code"
                                    className="font-mono"
                                    value={form.code}
                                    disabled={!isNew}
                                    onChange={(e) => setForm({ ...form, code: e.target.value })}
                                    autoFocus={isNew}
                                />
                            </Field>
                            <Field label="Порядок" htmlFor="entry-order">
                                <NumberInput id="entry-order" value={form.sortOrder} onValueChange={(v) => setForm({ ...form, sortOrder: v })} />
                            </Field>
                        </div>
                        <Field label="Значение" htmlFor="entry-name" error={errors.name}>
                            <Input id="entry-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
                        </Field>
                        <Field label="Коэффициент" htmlFor="entry-value" error={errors.value} hint="Для формул: lookup('код_справочника', код_значения). Пусто: не участвует">
                            <NumberInput id="entry-value" value={form.value} onValueChange={(v) => setForm({ ...form, value: v })} />
                        </Field>
                        {dictionary.isHierarchical && (
                            <Field label="Родитель" htmlFor="entry-parent">
                                <NativeSelect id="entry-parent" value={form.parentId} disabled={!isNew} onChange={(e) => setForm({ ...form, parentId: e.target.value })}>
                                    <option value="">Без родителя</option>
                                    {entries
                                        .filter((e) => entry === "new" || e.id !== entry?.id)
                                        .map((e) => (
                                            <option key={e.id} value={e.id}>
                                                {e.name} ({e.code})
                                            </option>
                                        ))}
                                </NativeSelect>
                            </Field>
                        )}
                        <div className="grid grid-cols-2 gap-4">
                            <Field label="Действует с" htmlFor="entry-from" error={errors.validFrom}>
                                <DateInput id="entry-from" className="w-full" value={form.validFrom} disabled={!isNew} onValueChange={(v) => setForm({ ...form, validFrom: v ?? "" })} />
                            </Field>
                            <Field label="Действует по" htmlFor="entry-to" error={errors.validTo} hint="Пусто: без срока">
                                <DateInput id="entry-to" className="w-full" value={form.validTo} disabled={!isNew} onValueChange={(v) => setForm({ ...form, validTo: v ?? "" })} />
                            </Field>
                        </div>
                        {!isNew && (
                            <p className="text-[13px] text-muted-foreground">
                                Код и период не меняются. Чтобы значение перестало действовать, закройте его датой; заявления и договоры со старым значением его сохранят.
                            </p>
                        )}
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={mutation.isPending}>
                            {isNew ? "Добавить" : "Сохранить"}
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

function CloseEntryDialog({ code, entry, onClose }: { code: string; entry: DictionaryEntry | null; onClose: () => void }) {
    const { close } = useEntryMutations();
    const [date, setDate] = React.useState(today());

    React.useEffect(() => {
        setDate(today());
        close.reset();
    }, [entry]);

    return (
        <Dialog open={entry !== null} onOpenChange={(open) => !open && onClose()}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Закрыть значение «{entry?.name}»?</DialogTitle>
                    <DialogDescription>С этой даты значение не предлагается в новых заявлениях. Прошлые документы его сохраняют.</DialogDescription>
                </DialogHeader>
                <ErrorBanner error={close.error} />
                <Field label="Действует по (не включая)" htmlFor="close-date">
                    <DateInput id="close-date" value={date} onValueChange={(v) => setDate(v ?? "")} />
                </Field>
                <DialogFooter>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button
                        pending={close.isPending}
                        onClick={() => entry && close.mutate({ code, id: entry.id, data: { validTo: date } }, { onSuccess: () => (toast.success("Значение закрыто"), onClose()) })}
                    >
                        Закрыть значение
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** The ⋯ menu of a user dictionary: rename, where it is used, archive, delete (mockup «Справочники: переименование, архив, удаление», вне ТЗ). */
function DictionaryActions({ dictionary }: { dictionary: Dictionary }) {
    const usage = useDictionaryUsage(dictionary.code);
    const { archive } = useDictionaryMutations();
    const [properties, setProperties] = React.useState<"name" | "usage" | null>(null);
    const [deleting, setDeleting] = React.useState(false);
    const uses = usage.data ? usage.data.characteristics.length + usage.data.products.length : null;

    const setArchived = (archived: boolean) =>
        archive.mutate({ code: dictionary.code, archived }, {
            onSuccess: () => toast.success(archived ? `Справочник «${dictionary.name}» перенесён в архив` : `Справочник «${dictionary.name}» возвращён из архива`),
            onError: (e) => toast.error(e.message),
        });

    return (
        <>
            <DropdownMenu>
                <DropdownMenuTrigger asChild>
                    <Button variant="outline" size="icon" className="size-9" aria-label="Действия со справочником">
                        <MoreHorizontal />
                    </Button>
                </DropdownMenuTrigger>
                <DropdownMenuContent align="end" className="w-[280px]">
                    <DropdownMenuItem onSelect={() => setProperties("name")}>
                        <Pencil />
                        Переименовать
                    </DropdownMenuItem>
                    <DropdownMenuItem onSelect={() => setProperties("usage")}>
                        <Clock />
                        Где используется
                        {uses !== null && <span className="tabular ml-auto text-xs text-muted-foreground">{uses}</span>}
                    </DropdownMenuItem>
                    <DropdownMenuSeparator />
                    {dictionary.isArchived ? (
                        <DropdownMenuItem onSelect={() => setArchived(false)}>
                            <ArchiveRestore />
                            Вернуть из архива
                        </DropdownMenuItem>
                    ) : (
                        <DropdownMenuItem onSelect={() => setArchived(true)}>
                            <Archive />
                            Перенести в архив
                        </DropdownMenuItem>
                    )}
                    <DropdownMenuItem disabled={!usage.data?.canDelete} onSelect={() => setDeleting(true)} className="flex-col items-start gap-0.5">
                        <span className="flex items-center gap-2">
                            <Trash2 />
                            Удалить
                        </span>
                        {usage.data && !usage.data.canDelete && (
                            <span className="pl-6 text-xs leading-snug text-muted-foreground">
                                Нельзя: справочник используется. Уберите его из характеристик и формул или перенесите в архив
                            </span>
                        )}
                    </DropdownMenuItem>
                </DropdownMenuContent>
            </DropdownMenu>
            <DictionarySheet
                dictionary={dictionary}
                open={properties !== null}
                focusUsage={properties === "usage"}
                onClose={() => setProperties(null)}
                onDelete={() => (setProperties(null), setDeleting(true))}
            />
            <DeleteDictionaryDialog dictionary={dictionary} entryCount={usage.data?.entryCount ?? 0} open={deleting} onClose={() => setDeleting(false)} />
        </>
    );
}

function DictionarySheet({
    dictionary,
    open,
    focusUsage,
    onClose,
    onDelete,
}: {
    dictionary: Dictionary;
    open: boolean;
    focusUsage: boolean;
    onClose: () => void;
    onDelete: () => void;
}) {
    const usage = useDictionaryUsage(dictionary.code, { query: { enabled: open } });
    const { update, archive } = useDictionaryMutations();
    const [form, setForm] = React.useState({ name: dictionary.name, description: dictionary.description ?? "" });
    const usageRef = React.useRef<HTMLHeadingElement>(null);
    const errors = update.error instanceof ApiError ? update.error.fieldErrors : {};
    const renamed = form.name.trim() !== dictionary.name;
    const changed = Number(renamed) + Number(form.description.trim() !== (dictionary.description ?? ""));

    React.useEffect(() => {
        if (open) {
            setForm({ name: dictionary.name, description: dictionary.description ?? "" });
            update.reset();
        }
    }, [open]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        update.mutate(
            { code: dictionary.code, data: { name: form.name, description: form.description.trim() || null } },
            { onSuccess: (d) => (toast.success(`Справочник «${d.name}» сохранён`), onClose()) },
        );
    };

    const data = usage.data;
    return (
        <Sheet open={open} onOpenChange={(o) => !o && onClose()}>
            <SheetContent
                aria-describedby={undefined}
                onOpenAutoFocus={(e) => {
                    if (focusUsage) {
                        e.preventDefault();
                        usageRef.current?.scrollIntoView();
                    }
                }}
            >
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <div className="text-xs text-muted-foreground">Свойства справочника</div>
                        <SheetTitle>{dictionary.name}</SheetTitle>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={update.error instanceof ApiError && update.error.status === 400 ? null : update.error} />
                        <Field
                            label="Название"
                            htmlFor="dict-rename"
                            error={errors.name}
                            hint={renamed ? `Было: «${dictionary.name}». Новое название сразу увидят в формах и фильтрах; подписанные договоры не изменятся` : undefined}
                        >
                            <Input id="dict-rename" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} autoFocus={!focusUsage} />
                        </Field>
                        <Field label="Код" hint="Код не меняется: по нему справочник связан с характеристиками и формулами">
                            <div className="flex h-9 items-center gap-2 rounded-md border bg-zinc-50 px-3 font-mono text-sm text-zinc-600">
                                <Lock className="size-3.5 text-zinc-400" aria-hidden="true" />
                                {dictionary.code}
                            </div>
                        </Field>
                        <Field
                            label={
                                <>
                                    Описание <span className="font-normal text-muted-foreground">необязательно</span>
                                </>
                            }
                            htmlFor="dict-description"
                            error={errors.description}
                        >
                            <Textarea id="dict-description" rows={2} value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} />
                        </Field>
                        <div className="flex items-center justify-between rounded-md border px-3.5 py-3 text-[13px]">
                            <span>
                                <span className="text-sm font-medium">Иерархия значений</span>
                                <br />
                                <span className="text-muted-foreground">Задаётся при создании справочника</span>
                            </span>
                            <span className={dictionary.isHierarchical ? "" : "text-zinc-400"}>{dictionary.isHierarchical ? "Да" : "Нет"}</span>
                        </div>

                        <div className="flex flex-col gap-2">
                            <h3 ref={usageRef} className="text-sm font-semibold">
                                Где используется
                            </h3>
                            {usage.error ? (
                                <ErrorBanner error={usage.error} />
                            ) : !data ? (
                                <Skeleton className="h-10" />
                            ) : data.characteristics.length + data.products.length === 0 ? (
                                <p className="text-[13px] text-muted-foreground">Нигде: ни в характеристиках, ни в формулах продуктов.</p>
                            ) : (
                                <div className="divide-y rounded-md border text-[13px]">
                                    {data.characteristics.map((c) => (
                                        <Link
                                            key={`c${c.id}`}
                                            to="/catalog/characteristics"
                                            search={{ q: c.code, archived: c.isArchived || undefined }}
                                            className="flex justify-between gap-3 px-3 py-2.5 hover:bg-zinc-50"
                                        >
                                            <span>
                                                Характеристика «{c.name}»{c.isArchived && <span className="text-muted-foreground"> · в архиве</span>}
                                            </span>
                                            <span className="text-right text-muted-foreground">
                                                {c.assetTypes.length > 0 ? `виды: ${c.assetTypes.join(", ")}` : "не входит в виды имущества"}
                                            </span>
                                        </Link>
                                    ))}
                                    {data.products.map((p) => (
                                        <Link
                                            key={`p${p.productId}`}
                                            to="/catalog/products/$productId"
                                            params={{ productId: String(p.productId) }}
                                            className="flex justify-between gap-3 px-3 py-2.5 hover:bg-zinc-50"
                                        >
                                            <span>Формулы продукта «{p.name}»</span>
                                            <span className="text-muted-foreground">
                                                {p.versions.length > 1 ? "версии" : "версия"} {p.versions.join(", ")}
                                            </span>
                                        </Link>
                                    ))}
                                </div>
                            )}
                        </div>

                        <div className="flex flex-col gap-2.5 rounded-md border border-red-200 p-3.5">
                            <div className="flex items-center justify-between gap-3">
                                <span className="text-[13px]">
                                    <b className="text-sm font-medium">{dictionary.isArchived ? "Вернуть из архива" : "Перенести в архив"}</b>
                                    <br />
                                    <span className="text-muted-foreground">
                                        {dictionary.isArchived
                                            ? "Справочник снова можно выбрать для новых характеристик"
                                            : "Справочник пропадёт из выбора для новых характеристик. Значения в документах останутся"}
                                    </span>
                                </span>
                                <Button
                                    variant="outline"
                                    size="sm"
                                    pending={archive.isPending}
                                    onClick={() =>
                                        archive.mutate({ code: dictionary.code, archived: !dictionary.isArchived }, {
                                            onSuccess: (d) => toast.success(d.isArchived ? "Справочник перенесён в архив" : "Справочник возвращён из архива"),
                                        })
                                    }
                                >
                                    {dictionary.isArchived ? "Вернуть" : "В архив"}
                                </Button>
                            </div>
                            <div className="h-px bg-zinc-100" />
                            <div className="flex items-center justify-between gap-3">
                                <span className="text-[13px]">
                                    <b className="text-sm font-medium">Удалить справочник</b>
                                    <br />
                                    <span className="text-muted-foreground">
                                        {data?.canDelete ? "Нигде не используется: можно удалить вместе со значениями" : "Недоступно: справочник используется (см. выше)"}
                                    </span>
                                </span>
                                <Button
                                    variant="outline"
                                    size="sm"
                                    className="border-red-200 text-red-600 hover:bg-red-50 hover:text-red-700"
                                    disabled={!data?.canDelete}
                                    onClick={onDelete}
                                >
                                    Удалить
                                </Button>
                            </div>
                        </div>
                    </SheetBody>
                    <SheetFooter>
                        {changed > 0 && <span className="mr-auto text-[13px] text-muted-foreground">Изменено: {changed === 1 ? "1 поле" : `${changed} поля`}</span>}
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={update.isPending} disabled={changed === 0}>
                            Сохранить
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

/** Deleting cannot be undone, so the code is typed to confirm it. */
function DeleteDictionaryDialog({ dictionary, entryCount, open, onClose }: { dictionary: Dictionary; entryCount: number; open: boolean; onClose: () => void }) {
    const navigate = useNavigate();
    const { remove } = useDictionaryMutations();
    const [typed, setTyped] = React.useState("");
    const confirmed = typed.trim() === dictionary.code;

    React.useEffect(() => {
        setTyped("");
        remove.reset();
    }, [open]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        if (!confirmed) return;
        remove.mutate({ code: dictionary.code }, {
            onSuccess: () => {
                toast.success(`Справочник «${dictionary.name}» удалён`);
                onClose();
                void navigate({ to: "/reference/dictionaries" });
            },
        });
    };

    return (
        <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
            <DialogContent role="alertdialog">
                <form onSubmit={submit} className="flex flex-col gap-4">
                    <DialogHeader>
                        <DialogTitle>Удалить справочник «{dictionary.name}»?</DialogTitle>
                        <DialogDescription>
                            Он нигде не используется: ни в характеристиках, ни в формулах продуктов. Вместе с ним удалятся значения ({entryCount}). Восстановить
                            справочник будет нельзя.
                        </DialogDescription>
                    </DialogHeader>
                    <ErrorBanner error={remove.error} />
                    <Field
                        label={
                            <span className="font-normal text-zinc-700">
                                Чтобы подтвердить, введите код <b className="font-mono font-medium">{dictionary.code}</b>
                            </span>
                        }
                        htmlFor="dict-confirm"
                    >
                        <Input id="dict-confirm" className="font-mono" autoComplete="off" value={typed} onChange={(e) => setTyped(e.target.value)} autoFocus />
                    </Field>
                    <DialogFooter>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" variant="destructive" disabled={!confirmed} pending={remove.isPending}>
                            Удалить справочник
                        </Button>
                    </DialogFooter>
                </form>
            </DialogContent>
        </Dialog>
    );
}
