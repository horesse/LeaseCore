import * as React from "react";
import { Link } from "@tanstack/react-router";
import { useQueries, useQuery } from "@tanstack/react-query";
import { Lock, Mail, Phone } from "lucide-react";
import { billingGetContract, getBillingGetContractQueryKey } from "@/api/generated/billing/billing";
import { useEmployeeList } from "@/api/generated/employees/employees";
import { searchSearchContracts } from "@/api/generated/search/search";
import type {
    AccountView,
    ApplicationListItem,
    ApplicationStatus,
    ContractHit,
    ContractSearchRequest,
    PartyDto as Party,
    PartyVersionDto as PartyVersion,
} from "@/api/generated/model";
import { apiKey, orNull } from "@/api/query";
import { Badge } from "@/components/ui/badge";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatDate, formatMoment, formatMoney, today } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { statusLabels as applicationStatusLabels } from "@/features/applications/api";
import { contractStatusLabels } from "@/features/contracts/api";
import { complianceLabel, useCompliance } from "./compliance";
import { addressKindLabels, contactKindLabels } from "./api";
import { Facts, useNames } from "./party-form";
import { describeChange } from "./party-history";

/** The client's contracts from the register index (SRC-1), with the viewer's visibility (ORG-6). */
export function usePartyContracts(clientId: number, enabled: boolean) {
    const body: ContractSearchRequest = { clientId, page: 1, pageSize: 200, descending: true };
    return useQuery({
        queryKey: [...apiKey("/api/search/contracts"), body],
        queryFn: ({ signal }) => searchSearchContracts(body, { signal }),
        enabled,
    });
}

/** PAY-8: the accounts of the contracts, for the debt and the next payment; staff only, a partner sees none. */
function useAccounts(contracts: ContractHit[] | undefined) {
    const { isStaff } = useSession();
    const results = useQueries({
        queries: (isStaff ? (contracts ?? []) : []).map((c) => ({
            queryKey: getBillingGetContractQueryKey(c.id),
            // An account not opened yet (or not visible) is no error here.
            queryFn: ({ signal }) => orNull(billingGetContract(c.id, undefined, { signal })),
        })),
    });
    const byContract = new Map<number, AccountView>();
    results.forEach((r) => r.data && byContract.set(r.data.contractId, r.data));
    return { byContract, loaded: isStaff && results.every((r) => !r.isLoading) };
}

const inWork: ApplicationStatus[] = ["Draft", "UnderReview", "Approved"];
const live = (c: ContractHit) => c.status === "Signed" || c.status === "Active";

/** The search index answers the status as a plain string, so an unknown one is shown as it came. */
const contractStatusLabel = (status: string) => (contractStatusLabels as Record<string, string | undefined>)[status] ?? status;

/** Sums per currency: «119 000,00 EUR · 3 000,00 USD». */
function byCurrency(items: { currency: string; amount: number }[]): string {
    const sums = new Map<string, number>();
    items.forEach((i) => sums.set(i.currency, (sums.get(i.currency) ?? 0) + i.amount));
    const parts = [...sums].filter(([, amount]) => amount !== 0).map(([currency, amount]) => `${formatMoney(amount)} ${currency}`);
    return parts.length > 0 ? parts.join(" · ") : "0,00";
}

function nextPayment(account: AccountView | undefined): string {
    const now = today();
    const charge = account?.charges
        .filter((c) => c.outstanding > 0 && c.dueDate >= now)
        .sort((a, b) => a.dueDate.localeCompare(b.dueDate))[0];
    return charge ? `${formatDate(charge.dueDate)} · ${formatMoney(charge.outstanding)} ${account!.currency}` : EMPTY;
}

function Panel({ title, action, children, className }: { title: string; action?: React.ReactNode; children: React.ReactNode; className?: string }) {
    return (
        <section className={className ?? "flex flex-col gap-2.5"} aria-label={title}>
            <div className="flex items-baseline justify-between">
                <h2 className="text-[15px] font-semibold">{title}</h2>
                {action}
            </div>
            {children}
        </section>
    );
}

function TabLink({ onClick, children }: { onClick: () => void; children: React.ReactNode }) {
    return (
        <button type="button" className="text-[13px] text-muted-foreground hover:text-foreground hover:underline" onClick={onClick}>
            {children}
        </button>
    );
}

/** PER-1 (P2Card): KPIs of a client, its contracts and applications, requisites, contacts, compliance, last changes. */
export function OverviewTab({
    party,
    contracts,
    applications,
    versions,
    onTab,
}: {
    party: Party;
    contracts?: ContractHit[];
    applications?: ApplicationListItem[];
    versions?: PartyVersion[];
    onTab: (tab: "deals" | "details" | "history") => void;
}) {
    const { has, isStaff } = useSession();
    const isClient = party.roles.some((r) => r.kind === "Client");
    const accounts = useAccounts(contracts);
    const active = contracts?.filter(live) ?? [];
    const working = applications?.filter((a) => inWork.includes(a.status)) ?? [];
    const lastApplication = applications?.[0];

    const kpis: [string, string, string][] = [
        ["Действующие договоры", String(active.length), active.length > 0 ? `на ${byCurrency(active.map((c) => ({ currency: c.currency, amount: c.cost })))}` : "нет"],
        [
            "Остаток долга",
            accounts.loaded ? byCurrency(active.flatMap((c) => (accounts.byContract.get(c.id) ? [{ currency: c.currency, amount: accounts.byContract.get(c.id)!.balance.debt }] : []))) : EMPTY,
            "по лицевым счетам",
        ],
        [
            "Просрочено",
            byCurrency((contracts ?? []).map((c) => ({ currency: c.currency, amount: c.overdue ?? 0 }))),
            (contracts ?? []).some((c) => (c.overdue ?? 0) > 0) ? "есть просрочка" : "нет просрочки",
        ],
        ["Заявления в работе", String(working.length), lastApplication ? `последнее ${formatDate(lastApplication.date)}` : "заявлений нет"],
    ];

    return (
        <div className="flex flex-col gap-5">
            {isClient && (
                <div className="grid grid-cols-4 rounded-lg border" aria-label="Показатели клиента" role="group">
                    {kpis.map(([label, value, hint], i) => (
                        <div key={label} className={`flex flex-col gap-1 px-4 py-3.5 ${i > 0 ? "border-l" : ""}`}>
                            <span className="text-xs text-muted-foreground">{label}</span>
                            <span className="tabular text-xl font-semibold" data-testid={`kpi-${i}`}>
                                {value}
                            </span>
                            <span className="text-xs text-muted-foreground">{hint}</span>
                        </div>
                    ))}
                </div>
            )}
            <div className="flex items-start gap-5">
                <div className="flex min-w-0 grow flex-col gap-5">
                    {party.kind !== "Organization" && <PersonPanels party={party} />}
                    {isClient && (
                        <Panel title="Договоры" action={<TabLink onClick={() => onTab("deals")}>Все договоры и заявления</TabLink>}>
                            <ContractsTable contracts={contracts?.slice(0, 5)} accounts={accounts.byContract} showMoney={isStaff} />
                        </Panel>
                    )}
                    {isClient && (
                        <Panel title="Заявления">
                            <ApplicationsTable applications={applications?.slice(0, 5)} />
                        </Panel>
                    )}
                    {party.kind === "Organization" && (
                        <Panel title="Реквизиты" action={<TabLink onClick={() => onTab("details")}>Все реквизиты</TabLink>}>
                            <RequisitesSummary party={party} />
                        </Panel>
                    )}
                </div>
                <aside className="flex w-[340px] shrink-0 flex-col gap-4">
                    <ContactsCard party={party} />
                    {isClient && isStaff && <ComplianceCard partyId={party.id} />}
                    {versions && (
                        <section className="flex flex-col gap-2.5 rounded-lg border p-4 text-[13px]" aria-label="Последние изменения">
                            <div className="flex items-baseline justify-between">
                                <h2 className="text-sm font-semibold">Последние изменения</h2>
                                <TabLink onClick={() => onTab("history")}>История</TabLink>
                            </div>
                            {versions.slice(0, 4).map((v, i) => (
                                <div key={v.validFrom} className="flex flex-col gap-0.5">
                                    <span>{describeChange(v, i === versions.length - 1)}</span>
                                    <span className="text-xs text-muted-foreground">
                                        {formatMoment(v.validFrom)} · {v.changedByName ?? v.changedBy ?? "система"}
                                    </span>
                                </div>
                            ))}
                        </section>
                    )}
                    {!has(Roles.PiiRead) && party.kind === "Organization" && <MaskNote />}
                </aside>
            </div>
        </div>
    );
}

/** PER-1: all contracts and applications of the client. */
export function DealsTab({ contracts, applications }: { contracts?: ContractHit[]; applications?: ApplicationListItem[] }) {
    const { isStaff } = useSession();
    const accounts = useAccounts(contracts);
    return (
        <div className="flex max-w-[1100px] flex-col gap-5">
            <Panel title="Договоры">
                <ContractsTable contracts={contracts} accounts={accounts.byContract} showMoney={isStaff} />
            </Panel>
            <Panel title="Заявления">
                <ApplicationsTable applications={applications} />
            </Panel>
        </div>
    );
}

function ContractsTable({ contracts, accounts, showMoney }: { contracts?: ContractHit[]; accounts: Map<number, AccountView>; showMoney: boolean }) {
    if (!contracts) return <Skeleton className="h-16" />;
    if (contracts.length === 0) return <p className="text-[13px] text-muted-foreground">Договоров нет</p>;
    return (
        <Table aria-label="Договоры клиента">
            <TableHeader>
                <TableRow>
                    <TableHead>Номер</TableHead>
                    <TableHead>Роль лица</TableHead>
                    <TableHead>Статус</TableHead>
                    {showMoney && <TableHead className="text-right">Остаток долга</TableHead>}
                    <TableHead className="text-right">Просрочено</TableHead>
                    {showMoney && <TableHead>Ближайший платёж</TableHead>}
                </TableRow>
            </TableHeader>
            <TableBody>
                {contracts.map((c) => {
                    const account = accounts.get(c.id);
                    return (
                        <TableRow key={c.id}>
                            <TableCell className="font-mono text-xs">
                                <Link to="/contracts/$contractId" params={{ contractId: String(c.id) }} className="hover:underline">
                                    {c.number}
                                </Link>
                            </TableCell>
                            <TableCell>Лизингополучатель</TableCell>
                            <TableCell>
                                <Badge variant={live(c) ? "secondary" : "outline"}>{contractStatusLabel(c.status)}</Badge>
                            </TableCell>
                            {showMoney && <TableCell className="tabular text-right">{account ? `${formatMoney(account.balance.debt)} ${c.currency}` : EMPTY}</TableCell>}
                            <TableCell className={`tabular text-right ${(c.overdue ?? 0) > 0 ? "font-medium text-orange-700" : ""}`}>
                                {c.overdue === null ? EMPTY : `${formatMoney(c.overdue)} ${c.currency}`}
                            </TableCell>
                            {showMoney && <TableCell className="tabular">{nextPayment(account)}</TableCell>}
                        </TableRow>
                    );
                })}
            </TableBody>
        </Table>
    );
}

function ApplicationsTable({ applications }: { applications?: ApplicationListItem[] }) {
    if (!applications) return <Skeleton className="h-16" />;
    if (applications.length === 0) return <p className="text-[13px] text-muted-foreground">Заявлений нет</p>;
    return (
        <Table aria-label="Заявления клиента">
            <TableBody>
                {applications.map((a) => (
                    <TableRow key={a.id}>
                        <TableCell className="w-44 font-mono text-xs">
                            <Link to="/applications/$applicationId" params={{ applicationId: String(a.id) }} className="hover:underline">
                                {a.number}
                            </Link>
                        </TableCell>
                        <TableCell>
                            {a.productName}
                            {a.totalCost !== null && ` · ${formatMoney(a.totalCost)} ${a.currency ?? ""}`}
                        </TableCell>
                        <TableCell>
                            <Badge variant="secondary">{applicationStatusLabels[a.status]}</Badge>
                        </TableCell>
                        <TableCell className="tabular text-muted-foreground">{formatDate(a.date)}</TableCell>
                    </TableRow>
                ))}
            </TableBody>
        </Table>
    );
}

function RequisitesSummary({ party }: { party: Party }) {
    const legalForms = useNames("legal-forms");
    const legal = party.addresses.find((a) => a.kind === "Legal");
    const account = party.bankAccounts[0];
    return (
        <div className="rounded-lg border p-4">
            <Facts
                items={[
                    ["Наименование", party.organization?.name],
                    ["ОПФ", legalForms.name(party.organization?.legalForm)],
                    ["Руководитель", party.organization?.headName],
                    ["Юридический адрес", legal ? [legal.postalCode, legal.city, legal.line].filter(Boolean).join(", ") : null],
                    [account ? `Счёт ${account.currencyCode}` : "Счёт", account ? <span className="font-mono text-xs">{account.iban}</span> : null],
                ]}
            />
        </div>
    );
}

/** P5Person: personal data of an individual and, for an employee, the employee record. */
function PersonPanels({ party }: { party: Party }) {
    const { has, isStaff } = useSession();
    const documents = useNames("document-types");
    const employees = useEmployeeList();
    const p = party.person!;
    const residence = party.addresses.find((a) => a.kind === "Residence");
    const phone = party.contacts.find((c) => c.kind === "Phone");
    const employee = isStaff && party.roles.some((r) => r.kind === "Employee") ? employees.data?.find((e) => e.partyId === party.id) : undefined;
    return (
        <div className="grid grid-cols-2 items-start gap-5">
            <section className="flex flex-col gap-3 rounded-lg border px-5 py-4" aria-label="Личные данные">
                <h2 className="text-[15px] font-semibold">Личные данные</h2>
                <Facts
                    items={[
                        ["ФИО", [p.lastName, p.firstName, p.middleName].filter(Boolean).join(" ")],
                        ["Дата рождения", /^\d{4}-/.test(p.birthDate) ? formatDate(p.birthDate) : p.birthDate],
                        [documents.name(p.documentType), <span className="font-mono">{p.documentNumber}</span>],
                        ["Адрес регистрации", residence ? [residence.city, residence.line].filter(Boolean).join(", ") : null],
                        ["Телефон", phone?.value],
                    ]}
                />
                {!has(Roles.PiiRead) && (
                    <div className="flex items-center gap-2 rounded-md bg-zinc-100 px-2.5 py-2 text-xs text-zinc-700">
                        <Lock className="size-3.5 shrink-0" aria-hidden />
                        Скрыто: нет права pii.read. Маскирует сервер, полные данные в браузер не приходят.
                    </div>
                )}
            </section>
            {employee && (
                <section className="flex flex-col gap-3 rounded-lg border px-5 py-4" aria-label="Работник">
                    <h2 className="text-[15px] font-semibold">Работник</h2>
                    <Facts
                        items={[
                            ["Табельный номер", <span className="font-mono">{employee.personnelNumber}</span>],
                            ["Должность", employee.position],
                            ["Принят", formatDate(employee.hiredOn)],
                            ...(employee.dismissedOn ? ([["Уволен", formatDate(employee.dismissedOn)]] as [string, React.ReactNode][]) : []),
                        ]}
                    />
                    <span className="text-xs text-muted-foreground">Данные работника правятся в «Администрирование › Сотрудники»</span>
                </section>
            )}
        </div>
    );
}

function ContactsCard({ party }: { party: Party }) {
    return (
        <section className="flex flex-col gap-2.5 rounded-lg border p-4 text-[13px]" aria-label="Контакты">
            <h2 className="text-sm font-semibold">Контакты</h2>
            {party.contacts.length === 0 && <span className="text-muted-foreground">Контактов нет</span>}
            {party.contacts.map((c, i) => (
                <div key={i} className="flex items-center gap-2.5">
                    {c.kind === "Phone" ? <Phone className="size-3.5 text-muted-foreground" aria-label={contactKindLabels.Phone} /> : <Mail className="size-3.5 text-muted-foreground" aria-label={contactKindLabels.Email} />}
                    <span>{c.value}</span>
                    {c.note && <span className="text-muted-foreground">{c.note}</span>}
                </div>
            ))}
            {party.addresses
                .filter((a) => a.kind !== "Residence")
                .map((a, i) => (
                    <div key={`a${i}`} className="flex flex-col">
                        <span className="text-xs text-muted-foreground">{addressKindLabels[a.kind]} адрес</span>
                        <span>{[a.postalCode, a.city, a.line].filter(Boolean).join(", ")}</span>
                    </div>
                ))}
        </section>
    );
}

/** PER-6: the latest decision with its author and comment. */
function ComplianceCard({ partyId }: { partyId: number }) {
    const compliance = useCompliance(partyId);
    const last = compliance.data?.decisions[0];
    const status = compliance.data?.status;
    return (
        <section className="flex flex-col gap-2 rounded-lg border p-4 text-[13px]" aria-label="Комплаенс">
            <h2 className="text-sm font-semibold">Комплаенс</h2>
            {!compliance.data ? (
                <Skeleton className="h-10" />
            ) : (
                <>
                    <span>
                        <b className="font-medium">{status && complianceLabel(status)}</b>
                        {last && ` · ${formatDate(last.decidedAt)}`}
                    </span>
                    {last?.decidedByName && <span className="text-muted-foreground">{last.decidedByName}</span>}
                    {last?.comment && <span className="leading-normal text-zinc-700">«{last.comment}»</span>}
                    {!last && <span className="text-muted-foreground">Проверки ещё не было</span>}
                </>
            )}
        </section>
    );
}

function MaskNote() {
    return (
        <div className="flex items-start gap-2 rounded-md bg-zinc-100 px-2.5 py-2 text-xs text-zinc-700">
            <Lock className="mt-px size-3.5 shrink-0" aria-hidden />
            Документы, счета, телефоны и комплаенс скрыты: нет права pii.read.
        </div>
    );
}
