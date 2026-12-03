import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { History, MoreHorizontal } from "lucide-react";
import { usePartyHistory } from "@/api/generated/parties/parties";
import type { PartyDto } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageBody, PageHeader, UnderlineTabs } from "@/components/common/page-header";
import type { Crumb } from "@/components/common/page";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { useOrgUnits } from "@/features/structure/queries";
import { ApiError } from "@/api/client";
import { ClientCardPage } from "./client-directory";
import { CompliancePanel } from "./compliance";
import { partnerKindLabels, useParty, usePartyApplications } from "./api";
import { PartyDetails } from "./party-form";
import { ApplicationsTab, ContractsTab, OverviewTab, useClientFacts, usePartyContracts } from "./party-overview";
import { HistoryTab } from "./party-history";
import { OrgEmployeesTab, useOrgEmployees } from "./org-employees-tab";
import { PartyFilesTab } from "./files-tab";
import { usePartyFileList } from "@/api/generated/parties/parties";
import { complianceShort, kindName, Pill } from "./registers";

export type PartyTab = "overview" | "contracts" | "applications" | "details" | "employees" | "files" | "history";

interface PartySearch {
    tab?: PartyTab;
    asOf?: string;
}

/** The register a card belongs to in the path over its title: clients first, then partners, then all parties. */
export function partyCrumb(party: Pick<PartyDto, "roles"> | undefined): Crumb {
    if (party?.roles.some((r) => r.kind === "Client")) return { label: "Клиенты", to: "/clients" };
    if (party?.roles.some((r) => r.kind === "Partner")) return { label: "Партнёры", to: "/partners" };
    return { label: "Все лица", to: "/parties" };
}

/**
 * PER-1–4 (design canvas P4): the party card. The title with the kind, roles and compliance, the key facts in a strip
 * under it instead of a side column, then tabs: overview, contracts, applications, requisites, history. Sensitive
 * fields come masked from the server without pii.read (ORG-9); the card never masks anything itself.
 */
export function PartyPage({ partyId }: { partyId: number }) {
    const search = useSearch({ from: "/parties/$partyId" }) as PartySearch;
    const navigate = useNavigate();
    const { has, isStaff } = useSession();
    const party = useParty(partyId, search.asOf);
    // PER-4: newest version first. A partner has no history (staff only), so the query is off for it.
    const history = usePartyHistory(partyId, { query: { enabled: isStaff } });
    const [complianceOpen, setComplianceOpen] = React.useState(false);
    const data = party.data;
    const isClient = data?.roles.some((r) => r.kind === "Client") ?? false;
    const contracts = usePartyContracts(partyId, isClient);
    const applications = usePartyApplications(partyId, isClient);
    const isOrg = !!data && data.kind !== "Individual";
    const employees = useOrgEmployees(partyId, isOrg && isStaff);
    const files = usePartyFileList(partyId, { query: { enabled: isStaff } });
    // ORG-20: the server offers editing (a deal manager with pii.read, ORG-9) and the compliance decision per party.
    const canEdit = !search.asOf && (data?.actions.includes("Edit") ?? false);
    const canDecide = !search.asOf && (data?.actions.includes("DecideCompliance") ?? false);
    const tab = search.tab ?? "overview";
    const setSearch = (patch: Partial<PartySearch>) =>
        void navigate({ to: ".", search: ((s: PartySearch) => ({ ...s, ...patch })) as never, replace: true });

    // ORG-13: a client of another unit is not found as a full card; every employee still sees its card.
    if (party.error instanceof ApiError && party.error.status === 404 && isStaff && !search.asOf) {
        return <ClientCardPage partyId={partyId} />;
    }

    if (party.error) {
        return (
            <PageBody>
                <PageHeader crumbs={[{ label: "Все лица", to: "/parties" }]} title="Лицо" />
                <ErrorBanner error={party.error} />
            </PageBody>
        );
    }

    if (!data) {
        return (
            <PageBody>
                <Skeleton className="h-16 w-[480px]" />
                <Skeleton className="h-60" />
            </PageBody>
        );
    }

    const tabs = [
        { key: "overview" as const, label: "Обзор" },
        ...(isOrg && isStaff ? [{ key: "employees" as const, label: "Сотрудники организации", count: employees.data?.length }] : []),
        ...(isClient
            ? [
                  { key: "contracts" as const, label: "Договоры", count: contracts.data?.total },
                  { key: "applications" as const, label: "Заявления", count: applications.data?.total },
              ]
            : []),
        { key: "details" as const, label: "Реквизиты и счета" },
        ...(isStaff ? [{ key: "files" as const, label: "Файлы", count: files.data?.length }] : []),
        ...(isStaff ? [{ key: "history" as const, label: "История", count: history.data?.length }] : []),
    ];

    return (
        <PageBody>
            <PageHeader
                crumbs={[partyCrumb(data), { label: data.displayName }]}
                title={data.displayName}
                titleTestId="party-name"
                actions={
                    <>
                        {isClient && has(Permissions.ApplicationWrite) && !search.asOf && (
                            <Button variant="outline" asChild>
                                <Link to="/applications/new" search={{ client: data.id } as never}>
                                    Новое заявление
                                </Link>
                            </Button>
                        )}
                        {canEdit && (
                            <Button variant="outline" asChild>
                                <Link to="/parties/$partyId/edit" params={{ partyId: String(data.id) }}>
                                    Изменить
                                </Link>
                            </Button>
                        )}
                        {isClient && canDecide && (
                            <DropdownMenu>
                                <DropdownMenuTrigger asChild>
                                    <Button variant="outline" size="icon" className="size-9" aria-label="Ещё действия">
                                        <MoreHorizontal />
                                    </Button>
                                </DropdownMenuTrigger>
                                <DropdownMenuContent align="end">
                                    <DropdownMenuItem onSelect={() => setComplianceOpen(true)}>Комплаенс-проверка</DropdownMenuItem>
                                </DropdownMenuContent>
                            </DropdownMenu>
                        )}
                    </>
                }
            >
                <PartyHeadline party={data} clientSince={isClient ? history.data?.at(-1)?.validFrom : undefined} />
                <PartyFacts party={data} contracts={isClient ? contracts.data?.items : undefined} />
            </PageHeader>

            <UnderlineTabs label="Разделы лица" current={tab} onSelect={(t) => setSearch({ tab: t === "overview" ? undefined : t })} items={tabs} />

            {search.asOf && (
                <div
                    role="status"
                    className="flex items-center justify-between rounded-[10px] border border-amber-200 bg-amber-50 px-3.5 py-2.5 text-[13px] text-amber-900"
                >
                    <span className="flex items-center gap-2">
                        <History className="size-4" aria-hidden />
                        Карточка на {formatMoment(search.asOf)}: так она выглядела в этот момент
                    </span>
                    <Button variant="outline" size="sm" onClick={() => setSearch({ asOf: undefined })}>
                        К текущим данным
                    </Button>
                </div>
            )}
            {tab === "overview" && (
                <OverviewTab
                    party={data}
                    contracts={contracts.data?.items}
                    applications={applications.data?.items}
                    versions={history.data}
                    onTab={(t) => setSearch({ tab: t })}
                />
            )}
            {tab === "contracts" && <ContractsTab contracts={contracts.data?.items} />}
            {tab === "applications" && <ApplicationsTab applications={applications.data?.items} />}
            {tab === "details" && (
                <div className="flex max-w-[960px] flex-col gap-4">
                    <PartyDetails party={data} />
                </div>
            )}
            {tab === "employees" && <OrgEmployeesTab party={data} />}
            {tab === "files" && <PartyFilesTab party={data} />}
            {tab === "history" && (
                <HistoryTab versions={history.data} loading={history.isLoading} onOpen={(asOf) => setSearch({ asOf, tab: "details" })} />
            )}
            {isClient && <CompliancePanel partyId={data.id} partyName={data.displayName} open={complianceOpen} onOpenChange={setComplianceOpen} />}
        </PageBody>
    );
}

/** «Организация · УНП 190812345 · Минск», then the roles and the compliance check as pills. */
function PartyHeadline({ party, clientSince }: { party: PartyDto; clientSince?: string }) {
    const city = party.addresses.find((a) => a.kind === "Legal" || a.kind === "Residence")?.city;
    const id = party.unp ? (
        <>
            УНП <span className="font-mono text-xs">{party.unp}</span>
        </>
    ) : party.person ? (
        <>
            документ <span className="font-mono text-xs">{party.person.documentNumber}</span>
        </>
    ) : null;
    const isClient = party.roles.some((r) => r.kind === "Client");
    return (
        <div className="flex flex-wrap items-center gap-1.5 text-[13px] text-zinc-600">
            <span>
                {kindName(party.kind)}
                {id && <> · {id}</>}
                {city && <> · {city}</>}
            </span>
            {party.roles.map((r) => (
                <Pill key={`${r.kind}-${r.partnerKind}`} className={r.kind === "Client" ? "border-green-200 bg-green-50 text-green-700" : undefined}>
                    {r.kind === "Client" ? "Клиент" : r.kind === "Employee" ? "Работник" : `Партнёр · ${partnerKindLabels[r.partnerKind!].toLowerCase()}`}
                </Pill>
            ))}
            {isClient && (
                <Pill
                    className={
                        party.compliance === "Approved"
                            ? "border-green-200 bg-green-50 text-green-700"
                            : party.compliance === "Rejected"
                              ? "border-red-200 bg-red-50 text-red-700"
                              : party.compliance === "ManualReview"
                                ? "border-orange-200 bg-orange-50 text-orange-800"
                                : undefined
                    }
                >
                    <span data-testid="compliance-status">Проверка: {party.compliance === "***" ? "***" : complianceShort[party.compliance].toLowerCase()}</span>
                </Pill>
            )}
            {clientSince && <span className="text-muted-foreground">клиент с {formatDate(clientSince)}</span>}
        </div>
    );
}

/** The strip of key facts under the title (design P4): who serves the party, its head, contracts, debt, overdue. */
function PartyFacts({ party, contracts }: { party: PartyDto; contracts?: Parameters<typeof useClientFacts>[0] }) {
    const { isStaff } = useSession();
    const units = useOrgUnits();
    const facts = useClientFacts(contracts);
    const isClient = party.roles.some((r) => r.kind === "Client");
    const items: [string, React.ReactNode][] = [
        [
            "Обслуживает",
            [units.data?.find((u) => u.id === party.ownerUnitId)?.name, party.names?.manager].filter(Boolean).join(" · ") || EMPTY,
        ],
        ...(party.organization ? ([["Руководитель", party.organization.headName || EMPTY]] as [string, React.ReactNode][]) : []),
        ...(isClient
            ? ([
                  ["Договоры", facts.loaded ? (facts.active > 0 ? `${facts.active} действуют` : "нет действующих") : "…"],
                  ...(isStaff
                      ? ([
                            ["Остаток долга", facts.debt ?? "…"],
                            ["Просрочка", facts.overdue ? <span className="text-red-700">{facts.overdue}</span> : <span className="text-green-700">нет</span>],
                        ] as [string, React.ReactNode][])
                      : []),
              ] as [string, React.ReactNode][])
            : []),
    ];
    return (
        <dl className="mt-1.5 flex flex-wrap text-[13px]" aria-label="Ключевые факты">
            {items.map(([label, value], i) => (
                <div key={label} className={i === 0 ? "flex flex-col gap-0.5 pr-5" : "flex flex-col gap-0.5 border-l px-5"}>
                    <dt className="text-xs text-muted-foreground">{label}</dt>
                    <dd className="tabular font-medium">{value}</dd>
                </div>
            ))}
        </dl>
    );
}
