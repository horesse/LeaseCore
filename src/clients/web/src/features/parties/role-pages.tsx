import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Search } from "lucide-react";
import { toast } from "sonner";
import type { PartnerKind, PartyListItem, PartyRole } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { FormSection, FormTabsLayout, SideNote } from "@/components/common/form-tabs";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { EMPTY } from "@/lib/format";
import { cn } from "@/lib/utils";
import { partnerKindLabels, roleLabel, useParties, useParty, usePartyMutations } from "./api";
import { fromParty } from "./party-editor";
import { ClientSection, PartnerSection, ServiceSection, useMyEmployeeId } from "./role-fields";
import type { ClientProfile, PartnerProfile } from "@/api/generated/model";
import { kindName, Pill } from "./registers";

type Target = "Client" | "Partner";
type Step = "party" | "kind" | "service" | "client" | "partner";

/** Design canvas P8: a client is a party that got the client role; the party is found first and created only if absent. */
export const NewClientPage = () => <RolePage target="Client" />;

/** Design canvas P9: a partner is a party with the partner role of one or both kinds. */
export const NewPartnerPage = () => <RolePage target="Partner" />;

const partnerKinds: PartnerKind[] = ["Supplier", "Agent"];

function hasTarget(roles: PartyRole[], target: Target, kinds: PartnerKind[] = partnerKinds) {
    return roles.some((r) => r.kind === target && (target === "Client" || kinds.includes(r.partnerKind!)));
}

function RolePage({ target }: { target: Target }) {
    const navigate = useNavigate();
    const isClient = target === "Client";
    const [q, setQ] = React.useState("");
    const [query, setQuery] = React.useState("");
    const [selected, setSelected] = React.useState<number>();
    const [kinds, setKinds] = React.useState<PartnerKind[]>(["Supplier"]);
    const [current, setCurrent] = React.useState<Step>("party");
    const myId = useMyEmployeeId();
    const [managerId, setManagerId] = React.useState<number | null | undefined>();
    const [client, setClient] = React.useState<ClientProfile>({ source: "Direct" });
    const [partner, setPartner] = React.useState<PartnerProfile>({});
    const [requestCompliance, setRequestCompliance] = React.useState(true);
    React.useEffect(() => {
        const t = setTimeout(() => setQuery(q.trim()), 300);
        return () => clearTimeout(t);
    }, [q]);
    const found = useParties({ q: query || undefined });
    const party = useParty(selected);
    const { update } = usePartyMutations();
    const register = isClient ? { label: "Клиенты", to: "/clients" } : { label: "Партнёры", to: "/partners" };
    const title = isClient ? "Новый клиент" : "Новый партнёр";
    const newRole = isClient ? "Client" : kinds.length === 1 ? kinds[0] : "Supplier";

    const data = party.data?.id === selected ? party.data : undefined;
    const already = data ? hasTarget(data.roles, target, isClient ? undefined : kinds) : false;
    // ORG-20: the role is added by editing the party, which the server offers only to a deal manager with pii.read.
    const canEdit = data?.actions.includes("Edit") ?? false;
    const ready = !!data && !already && canEdit && (isClient || kinds.length > 0);
    // The party keeps its responsible employee unless one is picked here; a party without one gets the caller.
    const manager = managerId === undefined ? (data?.managerId ?? myId) : managerId;
    const choose = (id: number) => {
        setSelected(id);
        setManagerId(undefined);
        setClient({ source: "Direct" });
        setPartner({});
    };

    const submit = () => {
        if (!data) return;
        const roles: PartyRole[] = isClient
            ? [{ kind: "Client", partnerKind: null }]
            : kinds.filter((k) => !hasTarget(data.roles, "Partner", [k])).map((k) => ({ kind: "Partner", partnerKind: k }));
        const body = fromParty(data);
        update.mutate(
            {
                id: data.id,
                data: {
                    ...body,
                    roles: [...body.roles, ...roles],
                    managerId: manager,
                    client: isClient ? client : body.client,
                    partner: isClient ? body.partner : { ...(data.partner ?? {}), ...partner },
                    requestCompliance: isClient && requestCompliance,
                },
            },
            {
                onSuccess: (p) => {
                    toast.success(isClient ? `«${p.displayName}» теперь клиент` : `«${p.displayName}» теперь партнёр`);
                    void navigate({ to: "/parties/$partyId", params: { partyId: String(p.id) } });
                },
            },
        );
    };

    const sections = [
        { key: "party", label: "Лицо", done: !!data },
        ...(isClient
            ? [
                  { key: "service", label: "Обслуживание", done: manager != null },
                  { key: "client", label: "Клиент", done: !!client.segment || !!client.source },
              ]
            : [
                  { key: "kind", label: "Вид партнёрства", done: kinds.length > 0 },
                  { key: "partner", label: "Соглашение", done: !!partner.agreementNumber },
              ]),
    ];

    return (
        <PageBody>
            <PageHeader crumbs={[register, { label: title }]} title={title} />
            <FormTabsLayout
                sections={sections}
                current={current}
                onSelect={(k) => setCurrent(k as Step)}
                actions={
                    <>
                        <span className="text-[13px] text-muted-foreground">
                            {data ? (already ? (isClient ? "Это лицо уже клиент" : "Это лицо уже партнёр этого вида") : `Выбрано: ${data.displayName}`) : "Выберите лицо"}
                        </span>
                        <div className="flex gap-2">
                            <Button variant="outline" asChild>
                                <Link to={register.to}>Отмена</Link>
                            </Button>
                            <Button disabled={!ready || update.isPending} onClick={submit}>
                                {isClient ? "Сделать клиентом" : "Сделать партнёром"}
                            </Button>
                        </div>
                    </>
                }
                aside={<Summary target={target} party={data} loading={!!selected && !data && !party.error} canEdit={canEdit} />}
            >
                {current === "party" ? (
                    <FormSection title="Лицо" hint={`Найдите лицо по названию, ФИО или УНП. ${isClient ? "Клиентом" : "Партнёром"} становится уже существующее лицо.`}>
                        <div className="relative">
                            <Search className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
                            <Input
                                aria-label="Поиск лица"
                                placeholder="Название, ФИО или УНП"
                                className="pl-9"
                                value={q}
                                onChange={(e) => setQ(e.target.value)}
                                autoFocus
                            />
                        </div>
                        {found.error && <ErrorBanner error={found.error} />}
                        <Candidates
                            items={found.data?.items}
                            target={target}
                            selected={selected}
                            onSelect={(id) => {
                                choose(id);
                                setCurrent(isClient ? "service" : "kind");
                            }}
                        />
                        <p className="text-[13px] text-muted-foreground">
                            Нет нужного лица? Создайте{" "}
                            <Link to="/parties/new" search={{ kind: "Individual", role: newRole } as never} className="font-medium text-foreground underline underline-offset-4">
                                физлицо
                            </Link>{" "}
                            или{" "}
                            <Link to="/parties/new" search={{ kind: "Organization", role: newRole } as never} className="font-medium text-foreground underline underline-offset-4">
                                организацию или ИП
                            </Link>
                            , {isClient ? "оно сразу станет клиентом" : "оно сразу станет партнёром"}.
                        </p>
                    </FormSection>
                ) : current === "service" ? (
                    <ServiceSection unitId={data?.ownerUnitId} managerId={manager ?? null} onChange={setManagerId} />
                ) : current === "client" ? (
                    <ClientSection
                        value={client}
                        onChange={setClient}
                        organizationId={data && data.kind !== "Individual" ? data.id : undefined}
                        requestCompliance={requestCompliance}
                        onRequestCompliance={setRequestCompliance}
                    />
                ) : current === "partner" ? (
                    <PartnerSection value={partner} onChange={setPartner} accounts={data?.bankAccounts ?? []} partyId={data?.id} />
                ) : (
                    <>
                    <FormSection title="Вид партнёрства" hint="Поставщик продаёт имущество, агент приводит клиентов. Можно отметить оба.">
                        <div className="flex flex-col gap-2.5">
                            {partnerKinds.map((k) => (
                                <label key={k} className="flex items-center gap-2.5 text-sm">
                                    <Checkbox
                                        checked={kinds.includes(k)}
                                        onCheckedChange={(v) => setKinds((ks) => (v === true ? [...ks, k] : ks.filter((x) => x !== k)))}
                                    />
                                    {partnerKindLabels[k]}
                                </label>
                            ))}
                        </div>
                    </FormSection>
                        <ServiceSection unitId={data?.ownerUnitId} managerId={manager ?? null} onChange={setManagerId} />
                    </>
                )}
            </FormTabsLayout>
        </PageBody>
    );
}

function Candidates({ items, target, selected, onSelect }: { items?: PartyListItem[]; target: Target; selected?: number; onSelect: (id: number) => void }) {
    if (!items) return <Skeleton className="h-32" />;
    if (items.length === 0) return <p className="py-2 text-[13px] text-muted-foreground">Никого не нашли.</p>;
    const label = target === "Client" ? ["уже клиент", "пока не клиент"] : ["уже партнёр", "пока не партнёр"];
    return (
        <div role="radiogroup" aria-label="Найденные лица" className="flex flex-col divide-y rounded-lg border">
            {items.slice(0, 8).map((p) => {
                const has = hasTarget(p.roles, target);
                return (
                    <button
                        key={p.id}
                        type="button"
                        role="radio"
                        aria-checked={selected === p.id}
                        onClick={() => onSelect(p.id)}
                        className={cn("flex items-center gap-3 px-3.5 py-2.5 text-left", selected === p.id ? "bg-orange-50" : "hover:bg-zinc-50")}
                    >
                        <span
                            aria-hidden
                            className={cn("size-4 shrink-0 rounded-full border-[1.5px]", selected === p.id ? "border-[5px] border-orange-600" : "border-zinc-300")}
                        />
                        <span className="flex grow flex-col">
                            <span className="text-sm font-medium">{p.displayName}</span>
                            <span className="text-xs text-muted-foreground">
                                {kindName(p.kind)}
                                {p.unp && <> · УНП {p.unp}</>}
                            </span>
                        </span>
                        <Pill className={has ? "border-green-200 bg-green-50 text-green-700" : undefined}>{has ? label[0] : label[1]}</Pill>
                    </button>
                );
            })}
        </div>
    );
}

function Summary({ target, party, loading, canEdit }: { target: Target; party?: ReturnType<typeof useParty>["data"]; loading: boolean; canEdit: boolean }) {
    if (loading) return <Skeleton className="h-32" />;
    if (!party)
        return (
            <SideNote>
                {target === "Client"
                    ? "Клиент это лицо с ролью клиента. Сначала найдите его среди лиц: дубль одного человека или организации ломает историю договоров."
                    : "Партнёр это лицо с ролью поставщика или агента. Сначала найдите его среди лиц, чтобы не завести дубль."}
            </SideNote>
        );
    return (
        <>
            <SideNote tone="box" title={party.displayName}>
                <dl className="flex flex-col gap-1.5">
                    <Row label="Тип">{kindName(party.kind)}</Row>
                    <Row label="УНП">{party.unp ?? EMPTY}</Row>
                    <Row label="Роли">{party.roles.length > 0 ? party.roles.map(roleLabel).join(", ") : "нет"}</Row>
                </dl>
                <Link to="/parties/$partyId" params={{ partyId: String(party.id) }} className="mt-2 inline-block text-[13px] underline-offset-4 hover:underline">
                    Открыть карточку
                </Link>
            </SideNote>
            {!canEdit && (
                <SideNote tone="warn" role="alert">
                    Добавить роль может менеджер по сделкам с доступом к персональным данным.
                </SideNote>
            )}
        </>
    );
}

function Row({ label, children }: { label: string; children: React.ReactNode }) {
    return (
        <div className="flex justify-between gap-3">
            <dt className="text-muted-foreground">{label}</dt>
            <dd className="text-right font-medium">{children}</dd>
        </div>
    );
}
