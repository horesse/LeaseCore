import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { History, MoreHorizontal } from "lucide-react";
import { usePartyHistory } from "@/api/generated/parties/parties";
import type { PartyDto } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import {
    DropdownMenu,
    DropdownMenuContent,
    DropdownMenuItem,
    DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs } from "@/components/common/page";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { useOrgUnits } from "@/features/admin/api";
import { ApiError } from "@/api/client";
import { ClientCardPage } from "./client-directory";
import { ComplianceBadge, CompliancePanel } from "./compliance";
import { kindLabels, roleLabel, useParty, usePartyApplications } from "./api";
import { PartyAvatar } from "./parties-page";
import { PartyDetails, PartyForm } from "./party-form";
import { DealsTab, OverviewTab, usePartyContracts } from "./party-overview";
import { HistoryTab } from "./party-history";

export type PartyTab = "overview" | "deals" | "details" | "history";

interface PartySearch {
    tab?: PartyTab;
    asOf?: string;
    edit?: boolean;
}

/**
 * PER-1–4 (design «Лица · новый дизайн», P2Card, P5Person): the party card. A header with the kind, roles and
 * compliance, then tabs: overview, contracts and applications, requisites, history. Sensitive fields come masked
 * from the server without pii.read (ORG-9); the card never masks anything itself.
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
    // ORG-20: the server offers editing (a deal manager with pii.read, ORG-9) and the compliance decision per party.
    const canEdit = !search.asOf && (data?.actions.includes("Edit") ?? false);
    const canDecide = !search.asOf && (data?.actions.includes("DecideCompliance") ?? false);
    const tab = search.tab ?? "overview";
    const setSearch = (patch: Partial<PartySearch>) =>
        void navigate({
            to: ".",
            search: ((s: PartySearch) => ({ ...s, ...patch })) as never,
            replace: true,
        });

    // ORG-13: a client of another unit is not found as a full card; every employee still sees its card.
    if (
        party.error instanceof ApiError &&
        party.error.status === 404 &&
        isStaff &&
        !search.asOf
    ) {
        return <ClientCardPage partyId={partyId} />;
    }

    if (party.error) {
        return (
            <>
                <Breadcrumbs
                    items={[
                        { label: "Данные" },
                        { label: "Лица", to: "/parties" },
                        { label: "Лицо" },
                    ]}
                />
                <div className="p-6">
                    <ErrorBanner error={party.error} />
                </div>
            </>
        );
    }

    if (data && search.edit && canEdit) {
        return (
            <>
                <Breadcrumbs
                    items={[
                        { label: "Данные" },
                        { label: "Лица", to: "/parties" },
                        { label: data.displayName },
                    ]}
                />
                <PartyForm
                    initial={data}
                    onCancel={() => setSearch({ edit: undefined })}
                    onSaved={() => setSearch({ edit: undefined })}
                />
            </>
        );
    }

    const created = history.data?.at(-1)?.validFrom;
    const dealsCount =
        (contracts.data?.total ?? 0) + (applications.data?.total ?? 0);
    const tabs: {
        key: PartyTab;
        label: string;
        count?: number;
        hidden?: boolean;
    }[] = [
        { key: "overview", label: "Обзор" },
        {
            key: "deals",
            label: "Договоры и заявления",
            count: dealsCount || undefined,
            hidden: !isClient,
        },
        { key: "details", label: "Реквизиты" },
        {
            key: "history",
            label: "История",
            count: history.data?.length,
            hidden: !isStaff,
        },
    ];

    return (
        <>
            <Breadcrumbs
                items={[
                    { label: "Данные" },
                    { label: "Лица", to: "/parties" },
                    { label: data?.displayName ?? "…" },
                ]}
            />
            {!data ? (
                <div className="flex flex-col gap-3 p-8">
                    <Skeleton className="h-12 w-[480px]" />
                    <Skeleton className="h-60" />
                </div>
            ) : (
                <>
                    <div className="flex items-start gap-4 px-8 pt-5">
                        <PartyAvatar
                            name={data.displayName}
                            kind={data.kind}
                            size="lg"
                        />
                        <div className="flex grow flex-col gap-1.5">
                            <div className="flex flex-wrap items-center gap-2">
                                <h1
                                    className="text-[22px] font-semibold tracking-tight"
                                    data-testid="party-name"
                                >
                                    {data.displayName}
                                </h1>
                                <Badge variant="outline">
                                    {kindLabels[data.kind]}
                                </Badge>
                                {data.roles.map((r) => (
                                    <Badge
                                        key={`${r.kind}-${r.partnerKind}`}
                                        variant="secondary"
                                    >
                                        {roleLabel(r)}
                                    </Badge>
                                ))}
                                {isClient && (
                                    <ComplianceBadge status={data.compliance} />
                                )}
                            </div>
                            <PartyMeta
                                party={data}
                                clientSince={isClient ? created : undefined}
                            />
                        </div>
                        <div className="flex gap-2">
                            {canEdit && (
                                <Button
                                    variant="outline"
                                    onClick={() => setSearch({ edit: true })}
                                >
                                    Изменить
                                </Button>
                            )}
                            {isClient &&
                                has(Roles.DealManager) &&
                                !search.asOf && (
                                    <Button asChild>
                                        <Link
                                            to="/applications/new"
                                            search={
                                                { client: data.id } as never
                                            }
                                        >
                                            Новое заявление
                                        </Link>
                                    </Button>
                                )}
                            {isClient &&
                                canDecide && (
                                    <DropdownMenu>
                                        <DropdownMenuTrigger asChild>
                                            <Button
                                                variant="outline"
                                                size="icon"
                                                className="size-9"
                                                aria-label="Ещё действия"
                                            >
                                                <MoreHorizontal />
                                            </Button>
                                        </DropdownMenuTrigger>
                                        <DropdownMenuContent align="end">
                                            <DropdownMenuItem
                                                onSelect={() =>
                                                    setComplianceOpen(true)
                                                }
                                            >
                                                Комплаенс-проверка
                                            </DropdownMenuItem>
                                        </DropdownMenuContent>
                                    </DropdownMenu>
                                )}
                        </div>
                    </div>

                    <nav
                        aria-label="Разделы лица"
                        className="mt-4 flex gap-1 border-b px-8"
                    >
                        {tabs
                            .filter((t) => !t.hidden)
                            .map((t) => (
                                <button
                                    key={t.key}
                                    type="button"
                                    aria-current={
                                        tab === t.key ? "page" : undefined
                                    }
                                    onClick={() =>
                                        setSearch({
                                            tab:
                                                t.key === "overview"
                                                    ? undefined
                                                    : t.key,
                                        })
                                    }
                                    className={cn(
                                        "-mb-px flex h-9 items-center border-b-2 px-3 text-sm",
                                        tab === t.key
                                            ? "border-foreground font-medium text-foreground"
                                            : "border-transparent text-muted-foreground hover:text-foreground",
                                    )}
                                >
                                    {t.label}
                                    {t.count !== undefined && (
                                        <span className="tabular ml-1.5 rounded-full bg-zinc-100 px-1.5 text-xs text-zinc-600">
                                            {t.count}
                                        </span>
                                    )}
                                </button>
                            ))}
                    </nav>

                    <div className="flex flex-col gap-5 px-8 py-6">
                        {search.asOf && (
                            <div
                                role="status"
                                className="flex items-center justify-between rounded-lg border border-amber-200 bg-amber-50 px-3.5 py-2.5 text-[13px] text-amber-900"
                            >
                                <span className="flex items-center gap-2">
                                    <History className="size-4" aria-hidden />
                                    Карточка на {formatMoment(search.asOf)}: так
                                    она выглядела в этот момент
                                </span>
                                <Button
                                    variant="outline"
                                    size="sm"
                                    onClick={() =>
                                        setSearch({ asOf: undefined })
                                    }
                                >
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
                        {tab === "deals" && (
                            <DealsTab
                                contracts={contracts.data?.items}
                                applications={applications.data?.items}
                            />
                        )}
                        {tab === "details" && (
                            <div className="flex max-w-[960px] flex-col gap-4">
                                <PartyDetails party={data} />
                            </div>
                        )}
                        {tab === "history" && (
                            <HistoryTab
                                versions={history.data}
                                loading={history.isLoading}
                                onOpen={(asOf) =>
                                    setSearch({
                                        asOf,
                                        tab: "details",
                                        edit: undefined,
                                    })
                                }
                            />
                        )}
                    </div>
                    {isClient && (
                        <CompliancePanel
                            partyId={data.id}
                            partyName={data.displayName}
                            open={complianceOpen}
                            onOpenChange={setComplianceOpen}
                        />
                    )}
                </>
            )}
        </>
    );
}

/** УНП or the document (masked without pii.read), the serving unit, and since when it is a client. */
function PartyMeta({
    party,
    clientSince,
}: {
    party: PartyDto;
    clientSince?: string;
}) {
    const units = useOrgUnits();
    const unit = units.data?.find((u) => u.id === party.ownerUnitId)?.name;
    return (
        <div className="flex flex-wrap gap-4 text-[13px] text-muted-foreground">
            {party.unp ? (
                <span>
                    УНП{" "}
                    <span className="font-mono text-foreground">
                        {party.unp}
                    </span>
                </span>
            ) : party.person ? (
                <span>
                    Документ{" "}
                    <span className="font-mono text-foreground">
                        {party.person.documentNumber}
                    </span>
                </span>
            ) : null}
            <span>{unit ?? EMPTY}</span>
            {clientSince && <span>Клиент с {formatDate(clientSince)}</span>}
        </div>
    );
}
