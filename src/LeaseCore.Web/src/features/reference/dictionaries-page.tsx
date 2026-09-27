import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Lock, MoreHorizontal } from "lucide-react";
import { toast } from "sonner";
import type { Dictionary, DictionaryEntry } from "@/api/types";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { DateInput } from "@/components/common/date-input";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { Breadcrumbs } from "@/components/common/page";
import { Pagination, paginate } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { EMPTY, formatDate, formatNumber, today } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { isActiveOn, useCreateDictionary, useDictionaries, useEntries, useEntryMutations } from "./api";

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
    const dictionaries = useDictionaries();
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
    const visible = (dictionaries ?? []).filter((d) => !term || d.name.toLowerCase().includes(term) || d.code.toLowerCase().includes(term));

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
                {has(Roles.ReferenceAdmin) && (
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
                </div>
            )}
            <CreateDictionarySheet open={creating} onOpenChange={setCreating} />
        </aside>
    );
}

function CreateDictionarySheet({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }) {
    const navigate = useNavigate();
    const create = useCreateDictionary();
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
        create.mutate(form, {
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
    const canEdit = has(Roles.ReferenceAdmin);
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
                    </div>
                    <p className="text-[13px] text-muted-foreground">
                        {dictionary.isSystem ? "Системный справочник" : "Пользовательский справочник"} · значения с периодом действия
                        {dictionary.isHierarchical && " · иерархический"}
                    </p>
                </div>
                {canEdit && <Button onClick={() => setEditing("new")}>Добавить значение</Button>}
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
    const { create, update } = useEntryMutations(dictionary.code);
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
                    code: form.code,
                    name: form.name,
                    sortOrder: form.sortOrder ?? 0,
                    validFrom: form.validFrom,
                    validTo: form.validTo || null,
                    parentId: form.parentId ? Number(form.parentId) : null,
                    value: form.value,
                },
                done,
            );
        } else if (entry) {
            update.mutate({ id: entry.id, name: form.name, sortOrder: form.sortOrder ?? 0, value: form.value }, done);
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
    const { close } = useEntryMutations(code);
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
                        onClick={() => entry && close.mutate({ id: entry.id, validTo: date }, { onSuccess: () => (toast.success("Значение закрыто"), onClose()) })}
                    >
                        Закрыть значение
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
