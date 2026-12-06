import { EditDrawer, Modal } from "@/components/common/modal";
import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { useToast } from "@/components/ui/notification";
import { useAccessRequestList, useAccessRequestRequestableRoles, useAccessRequestSettings } from "@/api/generated/access/access";
import type { AccessRequestRow, UnitAccessRequestState, UnitAccessSettingsDto } from "@/api/generated/model";
import { ApiError } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { PageHeader, UnderlineTabs } from "@/components/common/page-header";
import { formatDate, formatMoment, today } from "@/lib/format";
import { useSession } from "@/lib/session";
import { shortName } from "@/features/structure/api";
import { AdminLayout } from "./admin-layout";
import { depthOf, useAccessMutations, useOrgUnits } from "./api";
import { Badge } from "@/components/common/detail-ui";

export type RequestsTab = "Pending" | "Decided" | "Settings";

export interface RequestsSearch {
    tab?: RequestsTab;
}

const stateBadge: Record<UnitAccessRequestState, { label: string; tone: string }> = {
    Pending: { label: "Ждёт решения", tone: "border-amber-200 bg-amber-50 text-amber-800" },
    Approved: { label: "Одобрен", tone: "border-green-200 bg-green-50 text-green-800" },
    Rejected: { label: "Отклонён", tone: "border-red-200 bg-red-50 text-red-800" },
    Cancelled: { label: "Отменён", tone: "bg-zinc-100 text-zinc-600" },
};

/**
 * Design A9 «Доступ к подразделениям» (ORG-22): an employee asks to see another unit for a while; the head of that unit
 * decides, or the head above when it has none, else the access administrator. An approved request becomes an assignment
 * with an end date. What the caller may do with a request comes from its `actions` (ORG-20): who asked cancels and never
 * approves (ORG-21). The access administrator also sets per unit whether it takes requests and for how long at most.
 */
export function RequestsPage() {
    const search = useSearch({ from: "/admin/access-requests" }) as RequestsSearch;
    const navigate = useNavigate();
    const { isAdmin } = useSession();
    const tab = search.tab ?? "Pending";
    const list = useAccessRequestList({ tab: tab === "Decided" ? "Decided" : "Pending" });
    const data = list.data;
    const [asking, setAsking] = React.useState(false);
    const [rejecting, setRejecting] = React.useState<AccessRequestRow | null>(null);
    const { approve, cancel } = useAccessMutations();
    const items = data?.items ?? [];
    const decides = (data?.decides ?? false) || isAdmin;
    const tabs = [
        ...(decides
            ? [
                  { key: "Pending" as const, label: "Ждут решения", count: data?.counts.pending },
                  { key: "Decided" as const, label: "Решённые", count: data?.counts.decided },
              ]
            : []),
        ...(isAdmin ? [{ key: "Settings" as const, label: "Настройки подразделений" }] : []),
    ];

    return (
        <AdminLayout active="requests">
            <PageHeader
                crumbs={[{ label: "Администрирование" }, { label: "Доступ к подразделениям" }]}
                title="Доступ к подразделениям"
                actions={
                    <Button variant="outline" onClick={() => setAsking(true)}>
                        Запросить доступ
                    </Button>
                }
            >
                <p className="max-w-[760px] text-[13px] leading-[1.45] text-zinc-600">
                    Сотрудник просит временно видеть чужое подразделение. Решает руководитель этого подразделения, если его нет — руководитель выше, иначе
                    администратор доступа.
                </p>
            </PageHeader>
            {tabs.length > 1 && (
                <UnderlineTabs
                    label="Запросы доступа"
                    items={tabs}
                    current={tab}
                    onSelect={(t) => void navigate({ to: ".", search: { tab: t === "Pending" ? undefined : t } as never, replace: true })}
                />
            )}
            <ErrorBanner error={list.error ?? approve.error ?? cancel.error} />
            {tab === "Settings" ? (
                <UnitSettings />
            ) : list.isLoading ? (
                <Skeleton className="h-60" />
            ) : (
                data && (
                    <>
                        {decides &&
                            (items.length > 0 ? (
                                <div className="flex flex-col gap-3">
                                    {items.map((r) => (
                                        <RequestCard key={r.id} request={r} onReject={() => setRejecting(r)} />
                                    ))}
                                </div>
                            ) : (
                                <EmptyState title={tab === "Pending" ? "Новых запросов нет" : "Решённых запросов нет"} />
                            ))}
                        {tab === "Pending" && decides && (
                            <p className="text-[13px] text-muted-foreground">Одобренный запрос становится назначением с ограниченным сроком и появляется в разделе «Назначения».</p>
                        )}
                        {tab === "Pending" && (
                            <section className="flex flex-col gap-3" aria-labelledby="mine-title">
                                <h2 id="mine-title" className="text-sm font-semibold">
                                    Мои запросы
                                </h2>
                                {data.mine.length > 0 ? (
                                    data.mine.map((r) => <RequestCard key={r.id} request={r} mine onReject={() => setRejecting(r)} />)
                                ) : (
                                    <p className="text-[13px] text-muted-foreground">Вы пока ничего не запрашивали.</p>
                                )}
                            </section>
                        )}
                    </>
                )
            )}
            <AskDialog open={asking} onClose={() => setAsking(false)} />
            <RejectDialog request={rejecting} onClose={() => setRejecting(null)} />
        </AdminLayout>
    );
}

function RequestCard({ request: r, mine, onReject }: { request: AccessRequestRow; mine?: boolean; onReject: () => void }) {
    const toast = useToast();
    const { approve, cancel } = useAccessMutations();
    const state = stateBadge[r.state];
    const decided = r.decidedByName ? `решил ${shortName(r.decidedByName)}${r.decidedAt ? ` ${formatMoment(r.decidedAt)}` : ""}` : null;
    const facts = [r.roleName && `Роль: ${r.roleName}`, `до ${formatDate(r.validTo)}`, `запрошено ${formatMoment(r.requestedAt)}`, r.state === "Pending" ? `решает ${r.decider}` : decided];
    return (
        <article data-testid={`access-request-${r.id}`} className="flex items-center gap-4 border bg-card px-[18px] py-4">
            <div className="flex min-w-0 grow flex-col gap-1">
                <p className="text-sm">
                    {mine ? (
                        <>
                            Доступ к <b className="font-semibold">«{r.unitName}»</b>
                        </>
                    ) : (
                        <>
                            <b className="font-semibold">{r.employeeName}</b> <span className="text-zinc-600">из «{r.requesterUnitName}»</span> просит доступ к{" "}
                            <b className="font-semibold">«{r.unitName}»</b>
                        </>
                    )}
                    {r.state !== "Pending" && <Badge className={`ml-2 ${state.tone}`}>{state.label}</Badge>}
                </p>
                <p className="text-[13px] text-zinc-700">«{r.reason}»</p>
                <p className="text-xs text-muted-foreground">{facts.filter(Boolean).join(" · ")}</p>
                {r.comment && <p className="text-xs text-red-800">Причина отказа: {r.comment}</p>}
            </div>
            <div className="flex shrink-0 items-center gap-2">
                {r.actions.includes("Cancel") && (
                    <Button
                        variant="ghost"
                        pending={cancel.isPending && cancel.variables?.id === r.id}
                        onClick={() => cancel.mutate({ id: r.id }, { onSuccess: (x) => toast.success(`Запрос доступа к «${x.unitName}» отменён`) })}
                    >
                        Отменить
                    </Button>
                )}
                {r.actions.includes("Reject") && (
                    <Button variant="outline" onClick={onReject}>
                        Отклонить
                    </Button>
                )}
                {r.actions.includes("Approve") && (
                    <Button
                        pending={approve.isPending && approve.variables?.id === r.id}
                        onClick={() =>
                            approve.mutate({ id: r.id }, { onSuccess: (x) => toast.success(`${shortName(x.employeeName)}: доступ к «${x.unitName}» до ${formatDate(x.validTo)}`) })
                        }
                    >
                        Одобрить
                    </Button>
                )}
                {!mine && r.state === "Pending" && r.actions.includes("Reject") && !r.actions.includes("Approve") && (
                    <span className="text-xs text-muted-foreground">Свой запрос одобряет другой</span>
                )}
            </div>
        </article>
    );
}

function RejectDialog({ request, onClose }: { request: AccessRequestRow | null; onClose: () => void }) {
    const toast = useToast();
    const { reject } = useAccessMutations();
    const [comment, setComment] = React.useState("");
    React.useEffect(() => {
        setComment("");
        reject.reset();
    }, [request?.id]);
    return (
        <Modal
            open={request !== null}
            onClose={onClose}
            size="short"
            title="Отклонить запрос?"
            description={request ? `${shortName(request.employeeName)} просит доступ к «${request.unitName}» до ${formatDate(request.validTo)}.` : undefined}
            onSubmit={() =>
                request &&
                comment.trim() &&
                reject.mutate(
                    { id: request.id, data: { comment: comment.trim() } },
                    { onSuccess: (x) => (toast.success(`Запрос доступа к «${x.unitName}» отклонён`), onClose()) },
                )
            }
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" variant="destructive" pending={reject.isPending} disabled={!comment.trim()}>
                        Отклонить
                    </Button>
                </>
            }
        >
            <ErrorBanner error={reject.error} />
            <Field label="Причина" htmlFor="reject-comment" hint="Сотрудник увидит её в своём запросе">
                <Textarea id="reject-comment" value={comment} onChange={(e) => setComment(e.target.value)} />
            </Field>
        </Modal>
    );
}

function AskDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
    const toast = useToast();
    const units = useOrgUnits();
    const roles = useAccessRequestRequestableRoles({ query: { enabled: open } });
    const { ask } = useAccessMutations();
    const [unitId, setUnitId] = React.useState("");
    const [roleId, setRoleId] = React.useState("");
    const [validTo, setValidTo] = React.useState<string | null>(null);
    const [reason, setReason] = React.useState("");
    React.useEffect(() => {
        if (!open) return;
        setUnitId("");
        setRoleId("");
        setValidTo(null);
        setReason("");
        ask.reset();
    }, [open]);
    React.useEffect(() => {
        if (!roleId && roles.data?.length) setRoleId(String(roles.data[0].id));
    }, [roles.data, roleId]);
    const errors = ask.error instanceof ApiError ? ask.error.fieldErrors : {};
    const role = roles.data?.find((r) => String(r.id) === roleId);
    const ready = !!unitId && !!roleId && !!validTo && validTo >= today() && reason.trim().length > 0;
    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            size="card"
            title="Запросить доступ"
            description="Руководитель подразделения одобрит запрос, и вы увидите записи подразделения и всех нижестоящих до указанного дня."
            onSubmit={() =>
                ready &&
                ask.mutate(
                    { data: { unitId: Number(unitId), roleId: Number(roleId), validTo: validTo!, reason: reason.trim() } },
                    { onSuccess: (r) => (toast.success(`Запрос доступа к «${r.unitName}» отправлен`), onClose()) },
                )
            }
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={ask.isPending} disabled={!ready}>
                        Отправить запрос
                    </Button>
                </>
            }
        >
            <ErrorBanner error={ask.error instanceof ApiError && ask.error.status === 400 ? null : ask.error} />
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="Подразделение" htmlFor="ask-unit" error={errors.unitId}>
                    <SelectField id="ask-unit" value={unitId} onChange={(selection) => setUnitId(selection)}>
                        <option value="">Выберите подразделение</option>
                        {units.data?.map((u) => (
                            <option key={u.id} value={u.id} disabled={!!u.validTo && u.validTo <= today()}>
                                {"  ".repeat(depthOf(u))}
                                {u.name}
                            </option>
                        ))}
                    </SelectField>
                </Field>
                <Field label="Роль" htmlFor="ask-role" hint={role?.description} error={errors.roleId}>
                    <SelectField id="ask-role" value={roleId} onChange={(selection) => setRoleId(selection)}>
                        {roles.data?.map((r) => (
                            <option key={r.id} value={r.id}>
                                {r.name}
                            </option>
                        ))}
                    </SelectField>
                </Field>
            </div>
            <Field label="Последний день доступа" htmlFor="ask-to" error={errors.validTo ?? (validTo && validTo < today() ? "Не раньше сегодняшнего дня" : null)}>
                <DateInput id="ask-to" className="w-full" value={validTo} onValueChange={setValidTo} />
            </Field>
            <Field label="Зачем нужен доступ" htmlFor="ask-reason" error={errors.reason}>
                <Input id="ask-reason" value={reason} maxLength={500} placeholder="Замещение на время отпуска" onChange={(e) => setReason(e.target.value)} />
            </Field>
        </EditDrawer>
    );
}

/** Design A9, «Настройки подразделений»: whether a unit takes requests and for how many days at most. */
function UnitSettings() {
    const settings = useAccessRequestSettings();
    if (settings.isLoading) return <Skeleton className="h-60" />;
    return (
        <>
            <ErrorBanner error={settings.error} />
            <div className="overflow-hidden border bg-card">
                <Table aria-label="Настройки подразделений">
                    <TableHeader>
                        <TableRow>
                            <TableHead>Подразделение</TableHead>
                            <TableHead>Решает</TableHead>
                            <TableHead>Принимает запросы</TableHead>
                            <TableHead className="w-52">Срок доступа, не больше</TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {(settings.data ?? []).map((s) => (
                            <SettingsRow key={s.unitId} settings={s} />
                        ))}
                    </TableBody>
                </Table>
            </div>
            <p className="text-[13px] text-muted-foreground">Подразделение без руководителя передаёт решение руководителю выше; если такого нет, решает администратор доступа.</p>
        </>
    );
}

function SettingsRow({ settings: s }: { settings: UnitAccessSettingsDto }) {
    const toast = useToast();
    const { saveSettings } = useAccessMutations();
    const [days, setDays] = React.useState(String(s.maxDays));
    React.useEffect(() => setDays(String(s.maxDays)), [s.maxDays]);
    const save = (acceptsRequests: boolean, maxDays: number) =>
        saveSettings.mutate(
            { unitId: s.unitId, data: { acceptsRequests, maxDays } },
            {
                onSuccess: (x) => toast.success(`«${x.unitName}»: ${x.acceptsRequests ? `доступ до ${x.maxDays} дн.` : "запросы не принимаются"}`),
                onError: () => setDays(String(s.maxDays)),
            },
        );
    const commit = () => {
        const n = Number(days);
        if (Number.isInteger(n) && n >= 1 && n <= 366 && n !== s.maxDays) save(s.acceptsRequests, n);
        else setDays(String(s.maxDays));
    };
    return (
        <TableRow>
            <TableCell>
                <span style={{ paddingLeft: (s.unitPath.split(".").length - 1) * 14 }} className="font-medium">
                    {s.unitName}
                </span>
            </TableCell>
            <TableCell className="text-muted-foreground">{s.headName ? shortName(s.headName) : "руководитель не назначен"}</TableCell>
            <TableCell>
                <Checkbox
                    aria-label={`«${s.unitName}» принимает запросы`}
                    checked={s.acceptsRequests}
                    disabled={saveSettings.isPending}
                    onCheckedChange={(v) => save(v === true, s.maxDays)}
                />
            </TableCell>
            <TableCell>
                <span className="flex items-center gap-2">
                    <Input
                        aria-label={`Срок доступа к «${s.unitName}», дней`}
                        inputMode="numeric"
                        className="h-8 w-20 text-right tabular-nums"
                        disabled={!s.acceptsRequests}
                        value={days}
                        onChange={(e) => setDays(e.target.value.replace(/\D/g, ""))}
                        onBlur={commit}
                        onKeyDown={(e) => {
                            if (e.key === "Enter") {
                                e.preventDefault();
                                commit();
                            }
                        }}
                    />
                    <span className="text-[13px] text-muted-foreground">дней</span>
                </span>
            </TableCell>
        </TableRow>
    );
}
