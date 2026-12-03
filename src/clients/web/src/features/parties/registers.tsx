import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Search } from "lucide-react";
import type { ComplianceStatus, PartnerKind, PartyKind, PartyKindCounts, PartyListItem } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { ErrorBanner } from "@/components/common/error-banner";
import { ExportButton } from "@/components/common/export-button";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { PageBody, PageHeader, UnderlineTabs } from "@/components/common/page-header";
import { Pagination } from "@/components/common/pagination";
import { SortHead } from "@/components/common/sort-head";
import { EMPTY, formatDate, formatMoney } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { depthOf, useOrgUnits } from "@/features/structure/queries";
import { ClientDirectory } from "./client-directory";
import { complianceLabels } from "./compliance";
import { exportParties, kindLabels, partnerKindLabels, useParties, type PartiesFilter, type PartySort } from "./api";

type Register = "all" | "clients" | "partners";
type KindTab = "all" | PartyKind;

const kindTabLabels: Record<KindTab, string> = { all: "Все", Individual: "Физлица", Entrepreneur: "ИП", Organization: "Организации" };
const kindCount: Record<KindTab, keyof PartyKindCounts> = {
    all: "all",
    Individual: "individuals",
    Entrepreneur: "entrepreneurs",
    Organization: "organizations",
};

/** The kind's name in a row: an organization is «Организация» in the new design, not «Юрлицо». */
export const kindName = (kind: PartyKind) => (kind === "Organization" ? "Организация" : kindLabels[kind]);

/** PER-6 as the design's badge: green when passed, orange while waiting, red on refusal. */
const complianceTone: Record<ComplianceStatus, string> = {
    Approved: "border-green-200 bg-green-50 text-green-700",
    NotChecked: "border-zinc-200 bg-card text-zinc-700",
    ManualReview: "border-orange-200 bg-orange-50 text-orange-800",
    Rejected: "border-red-200 bg-red-50 text-red-700",
};
export const complianceShort: Record<ComplianceStatus, string> = {
    Approved: "Пройдена",
    NotChecked: "Не проверен",
    ManualReview: "Ждёт решения",
    Rejected: "Отказ",
};

export function Pill({ className, children }: { className?: string; children: React.ReactNode }) {
    return (
        <span className={cn("inline-flex h-[22px] items-center gap-1.5 rounded-full border bg-card px-2.5 text-xs font-medium whitespace-nowrap text-zinc-700", className)}>
            {children}
        </span>
    );
}

export function CompliancePill({ status }: { status: ComplianceStatus | "***" }) {
    if (status === "***") return <span className="text-muted-foreground">***</span>;
    return <Pill className={complianceTone[status]}>{complianceShort[status]}</Pill>;
}

const config: Record<
    Register,
    { title: string; kinds: KindTab[]; tabsLabel: string; empty: string; note?: string; searchLabel: string }
> = {
    all: {
        title: "Все лица",
        kinds: ["all", "Individual", "Entrepreneur", "Organization"],
        tabsLabel: "Тип лица",
        empty: "Никого не нашли. Проверьте написание или создайте новое лицо.",
        note: "Здесь все лица без учёта ролей. Клиенты и партнёры на своих страницах, там свои колонки и действия.",
        searchLabel: "Поиск по ФИО, наименованию или УНП",
    },
    clients: {
        title: "Клиенты",
        kinds: ["all", "Individual", "Entrepreneur", "Organization"],
        tabsLabel: "Тип клиента",
        empty: "Клиент не найден. Возможно, лицо уже есть в базе, но ещё не клиент: «Новый клиент» найдёт его по УНП.",
        searchLabel: "Поиск клиента",
    },
    partners: {
        title: "Партнёры",
        kinds: ["all", "Organization", "Entrepreneur", "Individual"],
        tabsLabel: "Тип партнёра",
        empty: "Партнёр не найден.",
        note: "Партнёром может быть организация, ИП или физлицо, например агент.",
        searchLabel: "Поиск партнёра",
    },
};

/**
 * PER-1, PER-2 (design canvas P1–P3): «Все лица», «Клиенты» and «Партнёры» are one register with the role set by the
 * page. Kind tabs with counts, a search box by name or UNP, the page's own filter chips and columns.
 */
function PartyRegister({ register }: { register: Register }) {
    const from = register === "all" ? "/parties" : register === "clients" ? "/clients" : "/partners";
    const search = useSearch({ from }) as PartiesFilter;
    const navigate = useNavigate();
    const { has, isPartner, isStaff } = useSession();
    const units = useOrgUnits();
    const page = search.page ?? 1;
    const setSearch = (patch: Partial<PartiesFilter>) =>
        void navigate({ to: ".", search: ((s: PartiesFilter) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    const role = register === "clients" ? "Client" : register === "partners" ? "Partner" : undefined;
    const filter: PartiesFilter = { ...search, role };
    const company = register === "clients" && isStaff && search.scope === "company";
    const parties = useParties(filter);
    const c = config[register];
    const kind = (c.kinds.find((k) => k !== "all" && k === search.kind) ?? "all") as KindTab;
    const unitName = (id: number) => units.data?.find((u) => u.id === id)?.name ?? EMPTY;
    const filtered = !!(search.q || search.compliance || search.unit || search.city || search.overdue || search.partnerKind);
    const sorting = {
        sort: search.sort ?? ("name" as PartySort),
        ascending: !search.desc,
        first: "asc" as const,
        onSort: (sort: PartySort, asc: boolean) => setSearch({ sort: sort === "name" ? undefined : sort, desc: asc ? undefined : true }),
    };
    const reset = () => setSearch({ q: undefined, compliance: undefined, unit: undefined, city: undefined, overdue: undefined, partnerKind: undefined });

    const canCreate = has(Permissions.PartyWrite) || (register === "all" && isPartner);
    const create =
        register === "all" ? { to: "/parties/new", label: "Новое лицо" } : register === "clients" ? { to: "/clients/new", label: "Новый клиент" } : { to: "/partners/new", label: "Новый партнёр" };

    const unitChip = (label: string) =>
        !isPartner && (
            <FilterChip label={label} value={search.unit ? unitName(search.unit) : null} onClear={() => setSearch({ unit: undefined })}>
                {(close) => (
                    <div className="flex max-h-72 flex-col overflow-y-auto">
                        {(units.data ?? []).map((u) => (
                            <FilterOption
                                key={u.id}
                                selected={search.unit === u.id}
                                onSelect={() => {
                                    setSearch({ unit: u.id });
                                    close();
                                }}
                            >
                                <span style={{ paddingLeft: depthOf(u) * 12 }}>{u.name}</span>
                            </FilterOption>
                        ))}
                    </div>
                )}
            </FilterChip>
        );

    const cityChip = (
        <FilterChip label="Город" value={search.city ?? null} onClear={() => setSearch({ city: undefined })}>
            {(close) => (
                <div className="flex max-h-72 flex-col overflow-y-auto">
                    {(parties.data?.cities ?? []).length === 0 && <span className="px-2 py-1.5 text-[13px] text-muted-foreground">Городов нет</span>}
                    {(parties.data?.cities ?? []).map((city) => (
                        <FilterOption
                            key={city}
                            selected={search.city === city}
                            onSelect={() => {
                                setSearch({ city });
                                close();
                            }}
                        >
                            {city}
                        </FilterOption>
                    ))}
                </div>
            )}
        </FilterChip>
    );

    const columns: { head: React.ReactNode; cell: (p: PartyListItem) => React.ReactNode; className?: string }[] =
        register === "all"
            ? [
                  { head: <SortHead label="Наименование / ФИО" field="name" {...sorting} />, cell: (p) => <NameCell party={p} /> },
                  { head: <TableHead className="w-[130px]">Тип</TableHead>, cell: (p) => <span className="text-zinc-600">{kindName(p.kind)}</span> },
                  { head: <SortHead label="УНП" field="unp" {...sorting} className="w-[130px]" />, cell: (p) => <Unp value={p.unp} /> },
                  { head: <TableHead>Город</TableHead>, cell: (p) => <span className="text-zinc-600">{p.city ?? EMPTY}</span> },
                  { head: <TableHead>Подразделение</TableHead>, cell: (p) => <span className="text-zinc-600">{unitName(p.ownerUnitId)}</span> },
              ]
            : register === "clients"
              ? [
                    { head: <SortHead label="Клиент" field="name" {...sorting} />, cell: (p) => <NameCell party={p} sub /> },
                    { head: <SortHead label="УНП" field="unp" {...sorting} className="w-[130px]" />, cell: (p) => <Unp value={p.unp} /> },
                    { head: <TableHead>Проверка</TableHead>, cell: (p) => <CompliancePill status={p.compliance} /> },
                    { head: <TableHead>Обслуживает</TableHead>, cell: (p) => <Serving unit={unitName(p.ownerUnitId)} manager={p.managerName} /> },
                    { head: <TableHead className="text-right">Договоров</TableHead>, cell: (p) => (p.contracts > 0 ? p.contracts : EMPTY), className: "tabular text-right" },
                    {
                        head: <TableHead className="text-right">Просрочка, BYN</TableHead>,
                        cell: (p) =>
                            p.overdueContracts > 0 ? (
                                <span className="font-semibold text-red-700">{p.overdueByn != null ? formatMoney(p.overdueByn) : `${p.overdueContracts} дог.`}</span>
                            ) : (
                                <span className="text-muted-foreground">{EMPTY}</span>
                            ),
                        className: "tabular text-right",
                    },
                ]
              : [
                    { head: <SortHead label="Партнёр" field="name" {...sorting} />, cell: (p) => <NameCell party={p} sub /> },
                    {
                        head: <TableHead>Вид</TableHead>,
                        cell: (p) => (
                            <span className="flex flex-wrap gap-1">
                                {p.roles
                                    .filter((r) => r.kind === "Partner" && r.partnerKind)
                                    .map((r) => (
                                        <Pill key={r.partnerKind}>{partnerKindLabels[r.partnerKind!]}</Pill>
                                    ))}
                            </span>
                        ),
                    },
                    { head: <SortHead label="УНП" field="unp" {...sorting} className="w-[130px]" />, cell: (p) => <Unp value={p.unp} /> },
                    { head: <TableHead>Курирует</TableHead>, cell: (p) => <Serving unit={unitName(p.ownerUnitId)} manager={p.managerName} /> },
                    { head: <TableHead>Договор с партнёром</TableHead>, cell: (p) => <Agreement party={p} /> },
                    {
                        head: <TableHead className="text-right">Заявлений за 30 дн.</TableHead>,
                        cell: (p) => (p.partnerApplications > 0 ? p.partnerApplications : EMPTY),
                        className: "tabular text-right",
                    },
                    { head: <TableHead className="text-right">Сделок</TableHead>, cell: (p) => (p.partnerContracts > 0 ? p.partnerContracts : EMPTY), className: "tabular text-right" },
                ];

    return (
        <PageBody>
            <PageHeader
                crumbs={[{ label: "Лица" }, { label: c.title }]}
                title={c.title}
                actions={
                    <>
                        {register === "clients" && isStaff && (
                            <div role="radiogroup" aria-label="Чьи клиенты" className="flex h-9 items-center rounded-lg bg-zinc-100 p-0.5 text-[13px]">
                                {[
                                    { scope: undefined, label: "Моего подразделения" },
                                    { scope: "company" as const, label: "Вся компания" },
                                ].map((o) => (
                                    <button
                                        key={o.label}
                                        type="button"
                                        role="radio"
                                        aria-checked={search.scope === o.scope}
                                        className={cn("h-8 rounded-md px-3", search.scope === o.scope ? "bg-card font-medium shadow-sm" : "text-muted-foreground hover:text-foreground")}
                                        onClick={() => setSearch({ scope: o.scope, q: undefined })}
                                    >
                                        {o.label}
                                    </button>
                                ))}
                            </div>
                        )}
                        {!company && <ExportButton onExport={() => exportParties(filter)} />}
                        {canCreate && (
                            <Button asChild>
                                <Link to={create.to}>{create.label}</Link>
                            </Button>
                        )}
                    </>
                }
            />

            {company ? (
                <ClientDirectory q={search.q} page={page} onSearch={(patch) => setSearch(patch)} />
            ) : (
                <>
                    <UnderlineTabs
                        label={c.tabsLabel}
                        current={kind}
                        onSelect={(k) => setSearch({ kind: k === "all" ? undefined : k })}
                        items={c.kinds.map((k) => ({ key: k, label: kindTabLabels[k], count: parties.data?.kinds[kindCount[k]] }))}
                    />

                    <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Фильтры">
                        <RegisterSearch label={c.searchLabel} value={search.q} onChange={(q) => setSearch({ q })} />
                        {register === "all" && (
                            <>
                                {unitChip("Подразделение")}
                                {cityChip}
                            </>
                        )}
                        {register === "clients" && (
                            <>
                                {unitChip("Обслуживает")}
                                <FilterChip label="Проверка" value={search.compliance ? complianceLabels[search.compliance] : null} onClear={() => setSearch({ compliance: undefined })}>
                                    {(close) =>
                                        (Object.keys(complianceLabels) as ComplianceStatus[]).map((s) => (
                                            <FilterOption
                                                key={s}
                                                selected={search.compliance === s}
                                                onSelect={() => {
                                                    setSearch({ compliance: s });
                                                    close();
                                                }}
                                            >
                                                {complianceLabels[s]}
                                            </FilterOption>
                                        ))
                                    }
                                </FilterChip>
                                {!isPartner && (
                                    <FilterChip label="Просрочка" value={search.overdue ? "есть" : null} onClear={() => setSearch({ overdue: undefined })}>
                                        {(close) => (
                                            <FilterOption
                                                selected={!!search.overdue}
                                                onSelect={() => {
                                                    setSearch({ overdue: true });
                                                    close();
                                                }}
                                            >
                                                Есть просроченный платёж
                                            </FilterOption>
                                        )}
                                    </FilterChip>
                                )}
                            </>
                        )}
                        {register === "partners" && (
                            <>
                                <FilterChip label="Вид" value={search.partnerKind ? partnerKindLabels[search.partnerKind] : null} onClear={() => setSearch({ partnerKind: undefined })}>
                                    {(close) =>
                                        (Object.keys(partnerKindLabels) as PartnerKind[]).map((k) => (
                                            <FilterOption
                                                key={k}
                                                selected={search.partnerKind === k}
                                                onSelect={() => {
                                                    setSearch({ partnerKind: k });
                                                    close();
                                                }}
                                            >
                                                {partnerKindLabels[k]}
                                            </FilterOption>
                                        ))
                                    }
                                </FilterChip>
                                {unitChip("Подразделение")}
                            </>
                        )}
                        {filtered && (
                            <Button variant="ghost" size="sm" className="text-muted-foreground" onClick={reset}>
                                Сбросить
                            </Button>
                        )}
                        <span className="grow" />
                        {search.q && parties.data && <span className="text-[13px] text-muted-foreground">Найдено {parties.data.total.toLocaleString("ru-RU")}</span>}
                    </div>

                    <ErrorBanner error={parties.error} />
                    <Table aria-label={c.title} className="bg-card">
                        <TableHeader>
                            <TableRow>{columns.map((col, i) => <React.Fragment key={i}>{col.head}</React.Fragment>)}</TableRow>
                        </TableHeader>
                        <TableBody>
                            {parties.isLoading
                                ? [0, 1, 2].map((i) => (
                                      <TableRow key={i}>
                                          <TableCell colSpan={columns.length}>
                                              <Skeleton className="h-8" />
                                          </TableCell>
                                      </TableRow>
                                  ))
                                : parties.data?.items.map((p) => (
                                      <TableRow
                                          key={p.id}
                                          className="h-[50px] cursor-pointer hover:bg-zinc-50"
                                          onClick={() => void navigate({ to: "/parties/$partyId", params: { partyId: String(p.id) } })}
                                      >
                                          {columns.map((col, i) => (
                                              <TableCell key={i} className={cn("whitespace-nowrap", col.className)}>
                                                  {col.cell(p)}
                                              </TableCell>
                                          ))}
                                      </TableRow>
                                  ))}
                        </TableBody>
                    </Table>
                    {parties.data && parties.data.total === 0 && (
                        <div className="flex flex-col items-center gap-3 rounded-xl border bg-card px-8 py-8 text-center text-[13px] text-muted-foreground">
                            {c.empty}
                            {filtered && (
                                <Button variant="outline" size="sm" onClick={reset}>
                                    Сбросить фильтры
                                </Button>
                            )}
                        </div>
                    )}
                    <Pagination total={parties.data?.total ?? 0} page={page} onPage={(n) => setSearch({ page: n > 1 ? n : undefined })} />
                    {c.note && <p className="text-[13px] text-muted-foreground">{isPartner ? "Здесь клиенты, которых вы привели." : c.note}</p>}
                </>
            )}
        </PageBody>
    );
}

function NameCell({ party, sub }: { party: PartyListItem; sub?: boolean }) {
    return (
        <span className="flex min-w-0 flex-col">
            <Link
                to="/parties/$partyId"
                params={{ partyId: String(party.id) }}
                className="truncate font-medium hover:underline"
                onClick={(e) => e.stopPropagation()}
            >
                {party.displayName}
            </Link>
            {sub && <span className="truncate text-xs text-muted-foreground">{[kindName(party.kind), party.headName].filter(Boolean).join(" · ")}</span>}
        </span>
    );
}

/** Design P3 «Договор с партнёром»: «№ П-14 до 31.12.2027», the commission under it; orange once it has ended. */
function Agreement({ party }: { party: PartyListItem }) {
    const a = party.agreement;
    if (!a?.number) return <span className="text-muted-foreground">не заключён</span>;
    const ended = a.validUntil != null && a.validUntil < new Date().toISOString().slice(0, 10);
    return (
        <span className="flex flex-col">
            <span className={cn(ended && "text-orange-700")}>
                № {a.number}
                {a.validUntil && ` до ${formatDate(a.validUntil)}`}
            </span>
            {a.commissionPercent != null && (
                <span className="text-xs text-muted-foreground">комиссия {a.commissionPercent.toLocaleString("ru-RU", { maximumFractionDigits: 2 })} %</span>
            )}
        </span>
    );
}

function Unp({ value }: { value: string | null }) {
    return <span className="tabular font-mono text-xs text-zinc-600">{value ?? EMPTY}</span>;
}

/** The register's text box: the name or the exact UNP, sent to the address after a short pause. */
function RegisterSearch({ label, value, onChange }: { label: string; value?: string; onChange: (q: string | undefined) => void }) {
    const [text, setText] = React.useState(value ?? "");
    React.useEffect(() => setText(value ?? ""), [value]);
    React.useEffect(() => {
        const timer = setTimeout(() => {
            const next = text.trim() || undefined;
            if (next !== (value || undefined)) onChange(next);
        }, 300);
        return () => clearTimeout(timer);
    }, [text]);
    return (
        <label className="flex h-9 w-[400px] max-w-full items-center gap-2 rounded-lg border border-input bg-card px-3 text-muted-foreground focus-within:border-ring focus-within:ring-[3px] focus-within:ring-ring/20">
            <Search className="size-4 shrink-0" aria-hidden />
            <Input
                type="search"
                aria-label={label}
                placeholder="ФИО, наименование или УНП"
                value={text}
                onChange={(e) => setText(e.target.value)}
                className="h-full border-0 bg-transparent p-0 shadow-none focus-visible:ring-0"
            />
        </label>
    );
}

export const AllPartiesPage = () => <PartyRegister register="all" />;
export const ClientsPage = () => <PartyRegister register="clients" />;
export const PartnersPage = () => <PartyRegister register="partners" />;

/** Design P1, P2: the serving unit and, under it, the responsible employee. */
function Serving({ unit, manager }: { unit: string; manager?: string | null }) {
    return (
        <span className="flex flex-col">
            <span>{unit}</span>
            {manager && <span className="text-xs text-muted-foreground">{manager}</span>}
        </span>
    );
}
