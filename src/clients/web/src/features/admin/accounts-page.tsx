import * as React from "react";
import { keepPreviousData } from "@tanstack/react-query";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { MoreHorizontal } from "lucide-react";
import { useAccountAdminList } from "@/api/generated/access/access";
import type { AccountKind, AccountRow, AccountStatus } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { PageHeader } from "@/components/common/page-header";
import { SearchInput } from "@/components/common/search-input";
import { EMPTY, formatMoment } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";
import { AdminLayout } from "./admin-layout";
import { useOrgUnits } from "./api";
import { LinkDialog } from "./link-dialog";
import { NewAccountDialog } from "./new-account-dialog";
import { PrevNext, Segmented, StatusPill, accountStatus } from "@/components/common/detail-ui";

export interface AccountsSearch {
    kind?: AccountKind;
    q?: string;
    status?: AccountStatus;
    linked?: boolean;
    unit?: number;
    page?: number;
    /** Opens «Новая учётная запись» (AdmSide «Сотрудники без учётной записи»). */
    create?: boolean;
}

const PAGE = 12;
const kindLabels: Record<AccountKind, string> = { Employee: "Сотрудник", Partner: "Партнёр" };

/**
 * Design A1 «Учётные записи»: every account of the company in Keycloak, whom it is linked to (an employee, a partner
 * and who of it signs in), its state, the second factor and the last sign-in. A new account and a link are modals (A4, A3).
 */
export function AccountsPage() {
    const search = useSearch({ from: "/admin/accounts" }) as AccountsSearch;
    const navigate = useNavigate();
    const setSearch = (patch: Partial<AccountsSearch>) =>
        void navigate({ to: ".", search: ((s: AccountsSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });
    const [text, setText] = React.useState(search.q ?? "");
    const q = useDebounced(text.trim());
    React.useEffect(() => {
        if ((search.q ?? "") !== q) setSearch({ q: q || undefined });
    }, [q]);
    const units = useOrgUnits();
    const [linking, setLinking] = React.useState<AccountRow | null>(null);
    const page = search.page ?? 1;
    const list = useAccountAdminList(
        { kind: search.kind, search: search.q, status: search.status, linked: search.linked, unitId: search.unit, page, pageSize: PAGE },
        { query: { placeholderData: keepPreviousData } },
    );
    const data = list.data;
    const unit = units.data?.find((u) => u.id === search.unit);

    return (
        <AdminLayout active="accounts">
            <PageHeader
                crumbs={[{ label: "Администрирование" }, { label: "Учётные записи" }]}
                title="Учётные записи"
                actions={<Button onClick={() => setSearch({ create: true })}>Создать учётную запись</Button>}
            />
            <div className="flex flex-wrap items-center gap-2.5">
                <Segmented
                    label="Тип учётной записи"
                    items={[
                        { key: "all" as const, label: "Все", count: data?.counts.all },
                        { key: "Employee" as const, label: "Сотрудники", count: data?.counts.employees },
                        { key: "Partner" as const, label: "Партнёры", count: data?.counts.partners },
                    ]}
                    current={search.kind ?? "all"}
                    onSelect={(k) => setSearch({ kind: k === "all" ? undefined : k })}
                />
                <SearchInput
                    aria-label="Поиск учётной записи"
                    placeholder="Логин, e-mail, ФИО или организация"
                    className="w-80"
                    value={text}
                    onChange={(e) => setText(e.target.value)}
                />
                <FilterChip label="Статус" value={search.status ? accountStatus[search.status].label : null} onClear={() => setSearch({ status: undefined })}>
                    {(close) =>
                        (Object.keys(accountStatus) as AccountStatus[]).map((s) => (
                            <FilterOption key={s} selected={search.status === s} onSelect={() => (setSearch({ status: s }), close())}>
                                {accountStatus[s].label}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
                <FilterChip
                    label="Связь с лицом"
                    value={search.linked === undefined ? null : search.linked ? "Связана" : "Не связана"}
                    onClear={() => setSearch({ linked: undefined })}
                >
                    {(close) => (
                        <>
                            <FilterOption selected={search.linked === true} onSelect={() => (setSearch({ linked: true }), close())}>
                                Связана
                            </FilterOption>
                            <FilterOption selected={search.linked === false} onSelect={() => (setSearch({ linked: false }), close())}>
                                Не связана
                            </FilterOption>
                        </>
                    )}
                </FilterChip>
                <FilterChip label="Подразделение" value={unit?.name ?? null} onClear={() => setSearch({ unit: undefined })}>
                    {(close) => (
                        <div className="max-h-80 overflow-y-auto">
                            {(units.data ?? []).map((u) => (
                                <FilterOption key={u.id} selected={u.id === search.unit} onSelect={() => (setSearch({ unit: u.id }), close())}>
                                    <span style={{ paddingLeft: (u.path.split(".").length - 1) * 12 }}>{u.name}</span>
                                </FilterOption>
                            ))}
                        </div>
                    )}
                </FilterChip>
            </div>
            <ErrorBanner error={list.error} />
            {list.isLoading ? (
                <Skeleton className="h-80" />
            ) : data && data.items.length > 0 ? (
                <div className="overflow-hidden rounded-xl border bg-card">
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead>Логин</TableHead>
                                <TableHead>Лицо</TableHead>
                                <TableHead>Тип</TableHead>
                                <TableHead>Статус</TableHead>
                                <TableHead>2FA</TableHead>
                                <TableHead>Последний вход</TableHead>
                                <TableHead className="w-12" />
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {data.items.map((a) => (
                                <TableRow key={a.subject}>
                                    <TableCell>
                                        <Link
                                            to="/admin/accounts/$subject"
                                            params={{ subject: a.subject }}
                                            className="font-mono text-[13px] font-medium hover:underline"
                                        >
                                            {a.login}
                                        </Link>
                                        {a.email && <div className="text-xs text-muted-foreground">{a.email}</div>}
                                    </TableCell>
                                    <TableCell>
                                        {a.partyName ? (
                                            <>
                                                <div>{a.partyName}</div>
                                                {a.partyDetails && <div className="text-xs text-muted-foreground">{a.partyDetails}</div>}
                                            </>
                                        ) : (
                                            <span className="flex items-center gap-2">
                                                <span className="inline-flex h-5 items-center rounded-full border border-orange-200 bg-orange-50 px-2 text-xs font-medium text-orange-800">
                                                    Не связана
                                                </span>
                                                <button type="button" className="text-[13px] underline underline-offset-4" onClick={() => setLinking(a)}>
                                                    Связать
                                                </button>
                                            </span>
                                        )}
                                    </TableCell>
                                    <TableCell>{kindLabels[a.kind]}</TableCell>
                                    <TableCell>
                                        <StatusPill status={a.status} />
                                    </TableCell>
                                    <TableCell className={a.twoFactor ? undefined : "text-muted-foreground"}>{a.twoFactor ? "Включена" : "Нет"}</TableCell>
                                    <TableCell className="text-muted-foreground tabular-nums">{a.lastSignIn ? formatMoment(a.lastSignIn) : EMPTY}</TableCell>
                                    <TableCell>
                                        <DropdownMenu>
                                            <DropdownMenuTrigger asChild>
                                                <Button variant="ghost" size="icon" aria-label={`Действия с ${a.login}`}>
                                                    <MoreHorizontal />
                                                </Button>
                                            </DropdownMenuTrigger>
                                            <DropdownMenuContent align="end">
                                                <DropdownMenuItem asChild>
                                                    <Link to="/admin/accounts/$subject" params={{ subject: a.subject }}>
                                                        Открыть
                                                    </Link>
                                                </DropdownMenuItem>
                                                <DropdownMenuItem onSelect={() => setLinking(a)}>{a.partyName ? "Изменить связь" : "Связать с лицом"}</DropdownMenuItem>
                                            </DropdownMenuContent>
                                        </DropdownMenu>
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                </div>
            ) : (
                data && <EmptyState title={search.q || search.status || search.linked !== undefined || search.unit ? "Ничего не нашлось" : "Учётных записей нет"} />
            )}
            {data && data.total > 0 && <PrevNext total={data.total} page={page} size={PAGE} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />}
            <NewAccountDialog open={!!search.create} onClose={() => setSearch({ create: undefined })} />
            <LinkDialog
                account={linking && { subject: linking.subject, login: linking.login, email: linking.email, kind: linking.kind }}
                onClose={() => setLinking(null)}
            />
        </AdminLayout>
    );
}
