import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { MoreHorizontal } from "lucide-react";
import { toast } from "sonner";
import type { DictionaryDto as Dictionary, EntryDto as DictionaryEntry } from "@/api/generated/model";
import { useDictionaryList, useDictionaryUsage } from "@/api/generated/reference-data/reference-data";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { PageHeader } from "@/components/common/page-header";
import { Pagination, paginate } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { EMPTY, formatDate, formatNumber, today } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { Badge } from "@/components/common/detail-ui";
import { NsiLayout } from "./nsi-layout";
import { DeleteDictionaryModal, DictionaryUsageModal, EditDictionaryModal, EntryModal } from "./dictionary-dialogs";
import { isActiveOn, plural, useDictionaryMutations, useEntries, useEntryMutations } from "./api";

export interface DictionarySearch {
    find?: string;
    state?: EntryState;
    page?: number;
}

export type EntryState = "active" | "upcoming" | "archived";

const stateLabels: Record<EntryState, string> = { active: "Действует", upcoming: "Будет действовать", archived: "В архиве" };
const stateTones: Record<EntryState, string> = {
    active: "border-green-200 bg-green-50 text-green-800",
    upcoming: "border-blue-200 bg-blue-50 text-blue-800",
    archived: "border-transparent bg-zinc-100 text-zinc-600",
};

const stateOf = (e: DictionaryEntry, on: string): EntryState => (isActiveOn(e, on) ? "active" : e.validFrom > on ? "upcoming" : "archived");

/** REF-1 without a dictionary chosen: the panel lists them, the page says to pick one. */
export function DictionariesIndex() {
    return (
        <NsiLayout active={{ dictionary: "" }}>
            <PageHeader crumbs={[{ label: "НСИ" }, { label: "Справочники" }]} title="Справочники" />
            <EmptyState title="Выберите справочник слева">Или создайте новый: «Новый справочник» внизу панели.</EmptyState>
        </NsiLayout>
    );
}

/**
 * Design R4 (REF-1, REF-2): a dictionary with its entries: code, name, the dictionary's own fields, the start of the
 * period and the state. The code of an entry never changes; an entry that documents hold is not deleted but goes to
 * the archive. Entries come in one by one or from an Excel file.
 */
export function DictionaryPage({ code }: { code: string }) {
    const dictionaries = useDictionaryList();
    const dictionary = dictionaries.data?.find((d) => d.code === code);
    return (
        <NsiLayout active={{ dictionary: code }}>
            {dictionaries.error ? (
                <ErrorBanner error={dictionaries.error} />
            ) : dictionaries.isLoading ? (
                <Skeleton className="h-10 w-80" />
            ) : !dictionary ? (
                <EmptyState title={`Справочника «${code}» нет`} />
            ) : (
                <DictionaryView key={dictionary.code} dictionary={dictionary} />
            )}
        </NsiLayout>
    );
}

function DictionaryView({ dictionary }: { dictionary: Dictionary }) {
    const search = useSearch({ strict: false }) as DictionarySearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const admin = has(Permissions.ReferenceWrite);
    const entries = useEntries(dictionary.code);
    const usage = useDictionaryUsage(dictionary.code);
    const { archive } = useDictionaryMutations();
    const { importExcel, close, reopen } = useEntryMutations();
    const [modal, setModal] = React.useState<"edit" | "usage" | "delete" | null>(null);
    const [editing, setEditing] = React.useState<{ entry: DictionaryEntry | null } | null>(null);
    const file = React.useRef<HTMLInputElement>(null);
    const setSearch = (patch: Partial<DictionarySearch>) => void navigate({ to: ".", search: ((s: DictionarySearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    const on = today();
    const all = entries.data ?? [];
    const names = new Map(all.map((e) => [e.id, e.name]));
    const find = (search.find ?? "").trim().toLowerCase();
    const rows = all.filter(
        (e) =>
            (!find || e.code.toLowerCase().includes(find) || e.name.toLowerCase().includes(find) || (e.synonyms ?? "").toLowerCase().includes(find)) &&
            (!search.state || stateOf(e, on) === search.state),
    );
    const page = search.page ?? 1;
    const hasValue = all.some((e) => e.value !== null);
    const activeCount = all.filter((e) => isActiveOn(e, on)).length;
    const characteristics = usage.data?.characteristics.length ?? 0;
    const products = usage.data?.products.length ?? 0;

    const facts = [
        `${activeCount} ${plural(activeCount, "запись", "записи", "записей")}`,
        usage.data &&
            (characteristics + products === 0
                ? "нигде не используется"
                : `используется ${[
                      characteristics > 0 && `в ${characteristics} ${plural(characteristics, "характеристике", "характеристиках", "характеристиках")} имущества`,
                      products > 0 && `в формулах ${products} ${plural(products, "продукта", "продуктов", "продуктов")}`,
                  ]
                      .filter(Boolean)
                      .join(" и ")}`),
    ].filter(Boolean);

    const setArchived = (archived: boolean) =>
        archive.mutate(
            { code: dictionary.code, archived },
            {
                onSuccess: () => toast.success(archived ? `Справочник «${dictionary.name}» перенесён в архив` : `Справочник «${dictionary.name}» возвращён из архива`),
                onError: (e) => toast.error(e.message),
            },
        );

    const upload = (f: File) =>
        importExcel.mutate(
            { code: dictionary.code, file: f },
            {
                onSuccess: (r) => {
                    const text = `Загружено: новых ${r.added}, обновлено ${r.updated}`;
                    if (r.errors.length === 0) toast.success(text);
                    else toast.warning(`${text}. Пропущено строк: ${r.errors.length}`, { description: r.errors.slice(0, 5).map((e) => `Строка ${e.row}: ${e.message}`).join("\n"), duration: 15_000 });
                },
                onError: (e) => toast.error(e.message),
            },
        );

    const entryArchive = (e: DictionaryEntry) =>
        stateOf(e, on) === "archived"
            ? reopen.mutate({ code: dictionary.code, id: e.id }, { onSuccess: () => toast.success(`«${e.name}» снова действует`), onError: (x) => toast.error(x.message) })
            : close.mutate({ code: dictionary.code, id: e.id, data: { validTo: on } }, { onSuccess: () => toast.success(`«${e.name}» в архиве`), onError: (x) => toast.error(x.message) });

    return (
        <>
            <PageHeader
                crumbs={[{ label: "НСИ" }, { label: "Справочники" }]}
                title={
                    <span className="flex flex-wrap items-center gap-2.5">
                        {dictionary.name}
                        <span className="rounded-md border bg-card px-[7px] py-0.5 font-mono text-xs font-normal tracking-normal text-muted-foreground">{dictionary.code}</span>
                        {dictionary.isSystem && <Badge>Системный</Badge>}
                        {dictionary.isArchived && <Badge className="border-transparent bg-zinc-100 text-zinc-600">В архиве</Badge>}
                    </span>
                }
                actions={
                    admin && (
                        <>
                            <Button variant="outline" onClick={() => setModal("edit")}>
                                {dictionary.isSystem ? "Поля" : "Переименовать"}
                            </Button>
                            <DropdownMenu>
                                <DropdownMenuTrigger asChild>
                                    <Button variant="outline" size="icon" className="size-9" aria-label="Действия со справочником">
                                        <MoreHorizontal />
                                    </Button>
                                </DropdownMenuTrigger>
                                <DropdownMenuContent align="end" className="w-[280px]">
                                    <DropdownMenuItem onSelect={() => setModal("usage")}>Где используется</DropdownMenuItem>
                                    {!dictionary.isSystem && (
                                        <>
                                            <DropdownMenuSeparator />
                                            <DropdownMenuItem onSelect={() => setArchived(!dictionary.isArchived)}>{dictionary.isArchived ? "Вернуть из архива" : "Перенести в архив"}</DropdownMenuItem>
                                            <DropdownMenuItem disabled={!usage.data?.canDelete} onSelect={() => setModal("delete")} className="flex-col items-start gap-0.5">
                                                Удалить
                                                {usage.data && !usage.data.canDelete && (
                                                    <span className="text-xs leading-snug text-muted-foreground">Нельзя: справочник используется. Уберите его из характеристик и формул или перенесите в архив</span>
                                                )}
                                            </DropdownMenuItem>
                                        </>
                                    )}
                                </DropdownMenuContent>
                            </DropdownMenu>
                            <Button onClick={() => setEditing({ entry: null })}>Добавить запись</Button>
                        </>
                    )
                }
            >
                <span className="-mt-1 text-[13px] text-zinc-600">{facts.join(" · ")}</span>
            </PageHeader>
            <div className="flex flex-wrap items-center gap-2" aria-label="Фильтры">
                <SearchInput aria-label="Поиск записи" placeholder="Код или название" className="w-[300px]" value={search.find ?? ""} onChange={(e) => setSearch({ find: e.target.value || undefined })} />
                <FilterChip label="Состояние" value={search.state ? stateLabels[search.state] : null} onClear={() => setSearch({ state: undefined })}>
                    {(closeChip) =>
                        (Object.keys(stateLabels) as EntryState[]).map((s) => (
                            <FilterOption key={s} selected={search.state === s} onSelect={() => (setSearch({ state: s }), closeChip())}>
                                {stateLabels[s]}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
                <span className="grow" />
                {admin && (
                    <>
                        <input
                            ref={file}
                            type="file"
                            accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                            className="hidden"
                            aria-label="Файл Excel"
                            onChange={(e) => {
                                const f = e.target.files?.[0];
                                if (f) upload(f);
                                e.target.value = "";
                            }}
                        />
                        <Button
                            variant="outline"
                            className="h-[34px]"
                            pending={importExcel.isPending}
                            title={`Первая строка: Код, Название${dictionary.fields.map((f) => `, ${f.name}`).join("")}, Действует с`}
                            onClick={() => file.current?.click()}
                        >
                            Загрузить из Excel
                        </Button>
                    </>
                )}
            </div>
            <ErrorBanner error={entries.error} />
            {entries.isLoading ? (
                <Skeleton className="h-60" />
            ) : rows.length === 0 ? (
                <EmptyState title={find || search.state ? "Ничего не нашлось" : "Записей пока нет"}>{!find && !search.state && admin && "Добавьте первую запись или загрузите их из Excel."}</EmptyState>
            ) : (
                <div className="overflow-x-auto rounded-xl border bg-card">
                    <Table aria-label="Записи справочника">
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-[140px]">Код</TableHead>
                                <TableHead>Название</TableHead>
                                {dictionary.isHierarchical && <TableHead>Родитель</TableHead>}
                                {dictionary.fields.map((f) => (
                                    <TableHead key={f.key}>{f.name}</TableHead>
                                ))}
                                {hasValue && <TableHead className="w-28 text-right">Коэффициент</TableHead>}
                                <TableHead className="w-[120px]">Действует с</TableHead>
                                <TableHead className="w-[150px]">Состояние</TableHead>
                                {admin && <TableHead className="w-11" />}
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {paginate(rows, page).map((e) => {
                                const state = stateOf(e, on);
                                return (
                                    <TableRow key={e.id} data-testid="entry-row">
                                        <TableCell className="font-mono text-xs">{e.code}</TableCell>
                                        <TableCell>
                                            {admin ? (
                                                <button type="button" className="text-left font-medium hover:underline" onClick={() => setEditing({ entry: e })}>
                                                    {e.name}
                                                </button>
                                            ) : (
                                                <span className="font-medium">{e.name}</span>
                                            )}
                                        </TableCell>
                                        {dictionary.isHierarchical && <TableCell className="text-zinc-600">{e.parentId ? (names.get(e.parentId) ?? EMPTY) : EMPTY}</TableCell>}
                                        {dictionary.fields.map((f) => (
                                            <TableCell key={f.key} className="text-zinc-600">
                                                <AttributeValue dictionaryCode={f.type === "Dictionary" ? f.dictionaryCode : null} type={f.type} value={e.attributes[f.key]} />
                                            </TableCell>
                                        ))}
                                        {hasValue && <TableCell className="text-right tabular-nums">{e.value === null ? "" : formatNumber(e.value)}</TableCell>}
                                        <TableCell className="text-zinc-600 tabular-nums">{formatDate(e.validFrom)}</TableCell>
                                        <TableCell>
                                            <Badge className={stateTones[state]}>{state === "upcoming" ? `С ${formatDate(e.validFrom)}` : stateLabels[state]}</Badge>
                                        </TableCell>
                                        {admin && (
                                            <TableCell>
                                                <DropdownMenu>
                                                    <DropdownMenuTrigger asChild>
                                                        <Button variant="ghost" size="icon" className="size-7 text-zinc-600" aria-label={`Действия с записью ${e.name}`}>
                                                            <MoreHorizontal />
                                                        </Button>
                                                    </DropdownMenuTrigger>
                                                    <DropdownMenuContent align="end">
                                                        <DropdownMenuItem onSelect={() => setEditing({ entry: e })}>Изменить</DropdownMenuItem>
                                                        <DropdownMenuItem onSelect={() => entryArchive(e)}>{state === "archived" ? "Вернуть из архива" : "В архив"}</DropdownMenuItem>
                                                    </DropdownMenuContent>
                                                </DropdownMenu>
                                            </TableCell>
                                        )}
                                    </TableRow>
                                );
                            })}
                        </TableBody>
                    </Table>
                </div>
            )}
            <Pagination total={rows.length} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            <p className={cn("text-[13px] text-muted-foreground")}>Код записи не меняется. Запись, на которую ссылаются договоры, нельзя удалить — только перевести в архив.</p>
            <EntryModal dictionary={dictionary} entry={editing?.entry ?? null} entries={all} open={editing !== null} onClose={() => setEditing(null)} />
            <EditDictionaryModal dictionary={dictionary} open={modal === "edit"} onClose={() => setModal(null)} />
            <DictionaryUsageModal dictionary={dictionary} open={modal === "usage"} onClose={() => setModal(null)} />
            <DeleteDictionaryModal dictionary={dictionary} entryCount={usage.data?.entryCount ?? 0} open={modal === "delete"} onClose={() => setModal(null)} />
        </>
    );
}

/** A field's value as the table shows it: an entry of another dictionary by its name, a date and a number the Russian way. */
function AttributeValue({ dictionaryCode, type, value }: { dictionaryCode: string | null; type: string; value: string | undefined }) {
    const entries = useEntries(dictionaryCode ?? undefined);
    if (!value) return <>{EMPTY}</>;
    if (dictionaryCode) return <>{entries.data?.find((e) => e.code === value)?.name ?? value}</>;
    if (type === "Date") return <>{formatDate(value)}</>;
    if (type === "Number") return <>{formatNumber(Number(value))}</>;
    return <>{value}</>;
}
