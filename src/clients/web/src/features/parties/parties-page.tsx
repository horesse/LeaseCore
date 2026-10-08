import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import type {
    ComplianceStatus,
    PartyKind,
    PartyListItem,
    PartyRoleKind,
} from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Skeleton } from "@/components/ui/skeleton";
import {
    Table,
    TableBody,
    TableCell,
    TableHead,
    TableHeader,
    TableRow,
} from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { Breadcrumbs } from "@/components/common/page";
import { Pagination } from "@/components/common/pagination";
import { SortHead } from "@/components/common/sort-head";
import { ExportButton } from "@/components/common/export-button";
import { EMPTY } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { depthOf, useOrgUnits } from "@/features/admin/api";
import { complianceLabels, type MaskedComplianceStatus } from "./compliance";
import { ClientDirectory } from "./client-directory";
import {
    exportParties,
    initials,
    kindLabels,
    roleLabel,
    useParties,
    type PartiesFilter,
    type PartySort,
} from "./api";

const tabs: {
    role?: PartyRoleKind;
    label: string;
    count: "all" | "clients" | "partners" | "employees";
}[] = [
    { label: "Все", count: "all" },
    { role: "Client", label: "Клиенты", count: "clients" },
    { role: "Partner", label: "Партнёры", count: "partners" },
    { role: "Employee", label: "Работники", count: "employees" },
];

const kindOrder: PartyKind[] = ["Organization", "Entrepreneur", "Individual"];

/** PER-6: the dot in front of the status; «***» (no pii.read) gets none. */
export const complianceDots: Record<ComplianceStatus, string> = {
    Approved: "bg-green-600",
    NotChecked: "bg-zinc-400",
    ManualReview: "bg-amber-500",
    Rejected: "bg-red-600",
};

/**
 * PER-1, PER-2: the party register (design «Лица · новый дизайн», P1Registry). Role tabs with counts, filters as chips
 * above the table and no text box: a party is found by UNP or name with Ctrl+K.
 */
export function PartiesPage() {
    const search = useSearch({ from: "/parties" }) as PartiesFilter;
    const navigate = useNavigate();
    const { has, isPartner, isStaff } = useSession();
    const company = isStaff && search.scope === "company";
    const units = useOrgUnits();
    const setSearch = (patch: Partial<PartiesFilter>) =>
        void navigate({
            to: ".",
            search: ((s: PartiesFilter) => ({
                ...s,
                page: undefined,
                ...patch,
            })) as never,
            replace: true,
        });

    const parties = useParties(search);
    const kinds = (search.kind?.split(",") ?? []) as PartyKind[];
    const filtered = !!(
        search.kind ||
        search.compliance ||
        search.unit ||
        search.overdue
    );
    const unitName = (id: number) =>
        units.data?.find((u) => u.id === id)?.name ?? EMPTY;
    const page = search.page ?? 1;
    const sorting = {
        sort: search.sort ?? ("name" as PartySort),
        ascending: !search.desc,
        first: "asc" as const,
        onSort: (sort: PartySort, asc: boolean) =>
            setSearch({
                sort: sort === "name" ? undefined : sort,
                desc: asc ? undefined : true,
            }),
    };
    const toggleKind = (kind: PartyKind, on: boolean) => {
        const next = kindOrder.filter((k) =>
            k === kind ? on : kinds.includes(k),
        );
        setSearch({ kind: next.length > 0 ? next.join(",") : undefined });
    };
    const reset = () =>
        setSearch({
            kind: undefined,
            compliance: undefined,
            unit: undefined,
            overdue: undefined,
        });

    return (
        <>
            <Breadcrumbs items={[{ label: "Данные" }, { label: "Лица" }]} />
            <div className="flex items-end justify-between gap-4 px-6 pt-5">
                <div className="flex flex-col gap-1">
                    <h1 className="text-[22px] font-semibold tracking-tight">
                        Лица
                    </h1>
                    <p className="text-[13px] text-muted-foreground">
                        {company ? (
                            "Все клиенты компании: кто клиент и какое подразделение его обслуживает. Полная карточка открыта обслуживающему подразделению и вышестоящим."
                        ) : (
                            <>
                                {isPartner
                                    ? "Клиенты, которых вы привели."
                                    : "Клиенты, партнёры и работники вашего подразделения и дочерних."}{" "}
                                Найти по УНП или названию:{" "}
                                <kbd className="rounded border bg-zinc-50 px-1 font-sans text-xs">
                                    Ctrl+K
                                </kbd>
                            </>
                        )}
                    </p>
                </div>
                <div className="flex items-center gap-2">
                    {isStaff && (
                        <div
                            role="radiogroup"
                            aria-label="Чьи лица"
                            className="flex h-9 items-center rounded-lg bg-zinc-100 p-0.5 text-[13px]"
                        >
                            {[
                                {
                                    scope: undefined,
                                    label: "Моего подразделения",
                                },
                                {
                                    scope: "company" as const,
                                    label: "Вся компания",
                                },
                            ].map((o) => (
                                <button
                                    key={o.label}
                                    type="button"
                                    role="radio"
                                    aria-checked={search.scope === o.scope}
                                    className={cn(
                                        "h-8 rounded-md px-3",
                                        search.scope === o.scope
                                            ? "bg-background font-medium shadow-sm"
                                            : "text-muted-foreground hover:text-foreground",
                                    )}
                                    onClick={() =>
                                        setSearch({
                                            scope: o.scope,
                                            q: undefined,
                                        })
                                    }
                                >
                                    {o.label}
                                </button>
                            ))}
                        </div>
                    )}
                    {!company && (
                        <ExportButton onExport={() => exportParties(search)} />
                    )}
                    {(has(Roles.DealManager) || isPartner) && (
                        <Button asChild>
                            <Link to="/parties/new">
                                <Plus />
                                Новое лицо
                            </Link>
                        </Button>
                    )}
                </div>
            </div>

            {company ? (
                <ClientDirectory
                    q={search.q}
                    page={page}
                    onSearch={(patch) => setSearch(patch)}
                />
            ) : (
                <>
                    <nav
                        aria-label="Роли"
                        className="mt-4 flex gap-1 border-b px-6"
                    >
                        {tabs.map((t) => {
                            const current = search.role === t.role;
                            return (
                                <button
                                    key={t.label}
                                    type="button"
                                    aria-current={current ? "page" : undefined}
                                    onClick={() => setSearch({ role: t.role })}
                                    className={cn(
                                        "-mb-px flex h-9 items-center border-b-2 px-3 text-sm",
                                        current
                                            ? "border-foreground font-medium text-foreground"
                                            : "border-transparent text-muted-foreground hover:text-foreground",
                                    )}
                                >
                                    {t.label}
                                    <span className="tabular ml-1.5 text-xs text-muted-foreground">
                                        {parties.data
                                            ? parties.data.counts[t.count]
                                            : ""}
                                    </span>
                                </button>
                            );
                        })}
                    </nav>

                    <div className="flex flex-col gap-3 px-6 pt-3 pb-6">
                        <div
                            className="flex flex-wrap items-center gap-2"
                            aria-label="Фильтры"
                            role="group"
                        >
                            <FilterChip
                                label="Тип"
                                value={
                                    kinds.length > 0
                                        ? kinds
                                              .map((k) => kindLabels[k])
                                              .join(", ")
                                        : null
                                }
                                onClear={() => setSearch({ kind: undefined })}
                            >
                                {() => (
                                    <div className="flex flex-col gap-1 p-1">
                                        {kindOrder.map((k) => (
                                            <label
                                                key={k}
                                                className="flex h-8 items-center gap-2 rounded-md px-2 text-[13px] hover:bg-zinc-100"
                                            >
                                                <Checkbox
                                                    checked={kinds.includes(k)}
                                                    onCheckedChange={(v) =>
                                                        toggleKind(
                                                            k,
                                                            v === true,
                                                        )
                                                    }
                                                />
                                                {kindLabels[k]}
                                            </label>
                                        ))}
                                    </div>
                                )}
                            </FilterChip>
                            <FilterChip
                                label="Комплаенс"
                                value={
                                    search.compliance
                                        ? complianceLabels[search.compliance]
                                        : null
                                }
                                onClear={() =>
                                    setSearch({ compliance: undefined })
                                }
                            >
                                {(close) =>
                                    (
                                        Object.keys(
                                            complianceLabels,
                                        ) as ComplianceStatus[]
                                    ).map((c) => (
                                        <FilterOption
                                            key={c}
                                            selected={search.compliance === c}
                                            onSelect={() => {
                                                setSearch({ compliance: c });
                                                close();
                                            }}
                                        >
                                            <span
                                                className={cn(
                                                    "mr-2 size-2 rounded-full",
                                                    complianceDots[c],
                                                )}
                                                aria-hidden
                                            />
                                            {complianceLabels[c]}
                                        </FilterOption>
                                    ))
                                }
                            </FilterChip>
                            {!isPartner && (
                                <FilterChip
                                    label="Подразделение"
                                    value={
                                        search.unit
                                            ? unitName(search.unit)
                                            : null
                                    }
                                    onClear={() =>
                                        setSearch({ unit: undefined })
                                    }
                                >
                                    {(close) => (
                                        <div className="flex max-h-72 flex-col overflow-y-auto">
                                            {(units.data ?? []).map((u) => (
                                                <FilterOption
                                                    key={u.id}
                                                    selected={
                                                        search.unit === u.id
                                                    }
                                                    onSelect={() => {
                                                        setSearch({
                                                            unit: u.id,
                                                        });
                                                        close();
                                                    }}
                                                >
                                                    <span
                                                        style={{
                                                            paddingLeft:
                                                                depthOf(u) * 12,
                                                        }}
                                                    >
                                                        {u.name}
                                                    </span>
                                                </FilterOption>
                                            ))}
                                        </div>
                                    )}
                                </FilterChip>
                            )}
                            {search.overdue ? (
                                <span
                                    className="flex h-8 items-center rounded-lg border bg-zinc-100 text-[13px]"
                                    data-testid="filter-chip"
                                >
                                    <span className="pr-1 pl-2.5">
                                        Есть просрочка
                                    </span>
                                    <button
                                        type="button"
                                        aria-label="Убрать фильтр «Есть просрочка»"
                                        className="flex h-full items-center rounded-r-lg pr-2 pl-1 text-muted-foreground hover:bg-zinc-200/60"
                                        onClick={() =>
                                            setSearch({ overdue: undefined })
                                        }
                                    >
                                        ×
                                    </button>
                                </span>
                            ) : (
                                <button
                                    type="button"
                                    className="flex h-8 items-center gap-1.5 rounded-lg border border-dashed border-zinc-300 bg-background px-2.5 text-[13px] hover:bg-zinc-50"
                                    onClick={() => setSearch({ overdue: true })}
                                >
                                    <Plus className="size-3.5" aria-hidden />
                                    Есть просрочка
                                </button>
                            )}
                            {filtered && (
                                <Button
                                    variant="ghost"
                                    size="sm"
                                    className="text-muted-foreground"
                                    onClick={reset}
                                >
                                    Сбросить
                                </Button>
                            )}
                        </div>

                        <ErrorBanner error={parties.error} />
                        <Table className="table-fixed">
                            <colgroup>
                                <col className="w-[300px]" />
                                <col className="w-[130px]" />
                                <col className="w-[190px]" />
                                <col className="w-[160px]" />
                                <col className="w-[150px]" />
                                <col />
                            </colgroup>
                            <TableHeader>
                                <TableRow>
                                    <SortHead
                                        label="Лицо"
                                        field="name"
                                        {...sorting}
                                    />
                                    <SortHead
                                        label="УНП"
                                        field="unp"
                                        {...sorting}
                                    />
                                    <TableHead>Роли</TableHead>
                                    <TableHead>Комплаенс</TableHead>
                                    <TableHead className="text-right">
                                        Договоры
                                    </TableHead>
                                    <TableHead className="pl-4">
                                        Подразделение
                                    </TableHead>
                                </TableRow>
                            </TableHeader>
                            <TableBody>
                                {parties.isLoading
                                    ? [0, 1, 2].map((i) => (
                                          <TableRow key={i}>
                                              <TableCell colSpan={6}>
                                                  <Skeleton className="h-8" />
                                              </TableCell>
                                          </TableRow>
                                      ))
                                    : parties.data?.items.map((p) => (
                                          <TableRow
                                              key={p.id}
                                              className="h-[52px] cursor-pointer hover:bg-zinc-50"
                                              onClick={() =>
                                                  void navigate({
                                                      to: "/parties/$partyId",
                                                      params: {
                                                          partyId: String(p.id),
                                                      },
                                                  })
                                              }
                                          >
                                              <TableCell>
                                                  <div className="flex min-w-0 items-center gap-2.5">
                                                      <PartyAvatar
                                                          name={p.displayName}
                                                          kind={p.kind}
                                                      />
                                                      <span className="flex min-w-0 flex-col">
                                                          <Link
                                                              to="/parties/$partyId"
                                                              params={{
                                                                  partyId:
                                                                      String(
                                                                          p.id,
                                                                      ),
                                                              }}
                                                              className="truncate font-medium hover:underline"
                                                              onClick={(e) =>
                                                                  e.stopPropagation()
                                                              }
                                                          >
                                                              {p.displayName}
                                                          </Link>
                                                          <span className="truncate text-xs text-muted-foreground">
                                                              {subtitle(p)}
                                                          </span>
                                                      </span>
                                                  </div>
                                              </TableCell>
                                              <TableCell className="tabular font-mono text-xs">
                                                  {p.unp ?? EMPTY}
                                              </TableCell>
                                              <TableCell>
                                                  <div className="flex flex-wrap gap-1">
                                                      {p.roles.map((r) => (
                                                          <span
                                                              key={`${r.kind}-${r.partnerKind}`}
                                                              className="inline-flex h-5 items-center rounded-full bg-zinc-100 px-2 text-[11px] font-medium text-zinc-700"
                                                          >
                                                              {roleLabel(r)}
                                                          </span>
                                                      ))}
                                                  </div>
                                              </TableCell>
                                              <TableCell>
                                                  {p.roles.some(
                                                      (r) =>
                                                          r.kind === "Client",
                                                  ) ? (
                                                      <ComplianceDot
                                                          status={p.compliance}
                                                      />
                                                  ) : (
                                                      <span className="text-muted-foreground">
                                                          {EMPTY}
                                                      </span>
                                                  )}
                                              </TableCell>
                                              <TableCell className="tabular text-right">
                                                  {p.contracts > 0
                                                      ? p.contracts
                                                      : EMPTY}
                                                  {p.overdueContracts > 0 && (
                                                      <span className="font-medium text-orange-700">
                                                          {" "}
                                                          · просрочка
                                                      </span>
                                                  )}
                                              </TableCell>
                                              <TableCell className="truncate pl-4 text-zinc-700">
                                                  {unitName(p.ownerUnitId)}
                                              </TableCell>
                                          </TableRow>
                                      ))}
                            </TableBody>
                        </Table>
                        {parties.data && parties.data.total === 0 && (
                            <EmptyState
                                title={
                                    filtered || search.role
                                        ? "Ничего не нашлось"
                                        : "Лиц пока нет"
                                }
                            >
                                {filtered ? (
                                    <Button
                                        variant="outline"
                                        size="sm"
                                        onClick={reset}
                                    >
                                        Сбросить фильтры
                                    </Button>
                                ) : (
                                    <span>
                                        {isPartner
                                            ? "Партнёр видит только лица, связанные с его заявлениями."
                                            : "Лица видны в пределах вашего подразделения и дочерних."}
                                    </span>
                                )}
                            </EmptyState>
                        )}
                        <Pagination
                            total={parties.data?.total ?? 0}
                            page={page}
                            onPage={(n) =>
                                setSearch({ page: n > 1 ? n : undefined })
                            }
                        />
                    </div>
                </>
            )}
        </>
    );
}

/** «Юрлицо · Иванов С. П.»: the kind, and the head of an organization. */
function subtitle(p: PartyListItem): string {
    return [kindLabels[p.kind], p.headName].filter(Boolean).join(" · ");
}

/** An organization gets a square, a person a circle. */
export function PartyAvatar({
    name,
    kind,
    size = "sm",
}: {
    name: string;
    kind: PartyKind;
    size?: "sm" | "lg";
}) {
    return (
        <span
            aria-hidden
            className={cn(
                "flex shrink-0 items-center justify-center font-semibold",
                size === "sm"
                    ? "size-8 bg-zinc-100 text-xs text-zinc-700"
                    : "size-12 bg-zinc-900 text-base text-zinc-50",
                kind === "Organization"
                    ? size === "sm"
                        ? "rounded-lg"
                        : "rounded-[10px]"
                    : "rounded-full",
                kind !== "Organization" &&
                    size === "lg" &&
                    "bg-zinc-100 text-zinc-700",
            )}
        >
            {initials(name)}
        </span>
    );
}

/** PER-6 in a table cell; masked («***») without pii.read. */
export function ComplianceDot({ status }: { status: MaskedComplianceStatus }) {
    return (
        <span className="inline-flex items-center gap-1.5 text-xs">
            {status !== "***" && (
                <span
                    className={cn(
                        "size-2 rounded-full",
                        complianceDots[status],
                    )}
                    aria-hidden
                />
            )}
            {status === "***" ? status : complianceLabels[status]}
        </span>
    );
}
