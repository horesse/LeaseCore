import * as React from "react";
import { toast } from "sonner";
import {
    useAccessRequestApprove,
    useAccessRequestAsk,
    useAccessRequestCancel,
    useAccessRequestList,
    useAccessRequestReject,
} from "@/api/generated/access-requests/access-requests";
import type { UnitAccessRequestDto as AccessRequest, UnitAccessRequestState } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { useInvalidate } from "@/api/query";
import { EMPTY, formatDate, formatMoment, today } from "@/lib/format";
import { depthOf, useOrgUnits } from "./api";

const stateLabels: Record<UnitAccessRequestState, string> = {
    Pending: "Ждёт решения",
    Approved: "Одобрен",
    Rejected: "Отклонён",
    Cancelled: "Отменён",
};

const stateTone: Record<UnitAccessRequestState, "secondary" | "success" | "warning" | "outline"> = {
    Pending: "outline",
    Approved: "success",
    Rejected: "warning",
    Cancelled: "secondary",
};

function useAccessRequestMutations() {
    const invalidate = useInvalidate();
    // An approval changes what the requester sees: the employee card shows the new grant.
    const mutation = { onSuccess: () => invalidate("/api/access-requests", "/api/employees") };
    return {
        ask: useAccessRequestAsk({ mutation }),
        approve: useAccessRequestApprove({ mutation }),
        reject: useAccessRequestReject({ mutation }),
        cancel: useAccessRequestCancel({ mutation }),
    };
}

/**
 * ORG-22: an employee asks for access to another unit for a while; the head of that unit or the reference-data
 * administrator decides here. What the caller may do with each request comes from the server (ORG-20): the one who
 * asked cancels and never approves (ORG-21).
 */
export function AccessRequestsPage() {
    const list = useAccessRequestList();
    const data = list.data;
    return (
        <>
            <Breadcrumbs items={[{ label: "Администрирование" }, { label: "Доступ к подразделениям" }]} />
            <div className="flex flex-col gap-6 p-6">
                <PageTitle title="Доступ к подразделениям" />
                <ErrorBanner error={list.error} />
                {list.isLoading && <Skeleton className="h-40" />}
                {data && (
                    <>
                        {data.approves && (
                            <section className="space-y-3" aria-labelledby="incoming-title">
                                <h2 id="incoming-title" className="text-sm font-semibold">
                                    На решении
                                </h2>
                                {data.incoming.length ? (
                                    <RequestTable requests={data.incoming} incoming />
                                ) : (
                                    <p className="text-[13px] text-muted-foreground">Новых запросов нет.</p>
                                )}
                            </section>
                        )}
                        <AskForm />
                        <section className="space-y-3" aria-labelledby="mine-title">
                            <h2 id="mine-title" className="text-sm font-semibold">
                                Мои запросы
                            </h2>
                            {data.mine.length ? (
                                <RequestTable requests={data.mine} />
                            ) : (
                                <EmptyState title="Запросов пока нет" />
                            )}
                        </section>
                    </>
                )}
            </div>
        </>
    );
}

function AskForm() {
    const units = useOrgUnits();
    const { ask } = useAccessRequestMutations();
    const [unitId, setUnitId] = React.useState<number | null>(null);
    const [validTo, setValidTo] = React.useState<string | null>(null);
    const [reason, setReason] = React.useState("");
    return (
        <form
            className="max-w-2xl space-y-3 rounded-md border p-4"
            aria-labelledby="ask-title"
            onSubmit={(e) => {
                e.preventDefault();
                if (unitId && validTo)
                    ask.mutate(
                        { data: { unitId, validTo, reason } },
                        {
                            onSuccess: (r) => (
                                toast.success(`Запрос доступа к «${r.unitName}» отправлен`), setUnitId(null), setValidTo(null), setReason("")
                            ),
                        },
                    );
            }}
        >
            <h2 id="ask-title" className="text-sm font-semibold">
                Запросить доступ
            </h2>
            <p className="text-[13px] text-muted-foreground">
                Руководитель подразделения или администратор НСИ одобрит запрос, и вы увидите записи подразделения и всех нижестоящих до
                указанного дня.
            </p>
            <ErrorBanner error={ask.error} />
            <div className="grid grid-cols-2 gap-3">
                <Field label="Подразделение" htmlFor="ask-unit">
                    <NativeSelect id="ask-unit" value={unitId ?? ""} onChange={(e) => setUnitId(e.target.value ? Number(e.target.value) : null)}>
                        <option value="">Выберите подразделение</option>
                        {units.data?.map((u) => (
                            <option key={u.id} value={u.id} disabled={!!u.validTo && u.validTo <= today()}>
                                {"  ".repeat(depthOf(u))}
                                {u.name}
                            </option>
                        ))}
                    </NativeSelect>
                </Field>
                <Field label="Последний день доступа" htmlFor="ask-to">
                    <DateInput id="ask-to" value={validTo} onValueChange={setValidTo} />
                </Field>
            </div>
            <Field label="Зачем нужен доступ" htmlFor="ask-reason">
                <Input id="ask-reason" value={reason} maxLength={500} placeholder="Замещение на время отпуска" onChange={(e) => setReason(e.target.value)} />
            </Field>
            <div className="flex justify-end">
                <Button type="submit" pending={ask.isPending} disabled={!unitId || !validTo || !reason.trim()}>
                    Отправить запрос
                </Button>
            </div>
        </form>
    );
}

function RequestTable({ requests, incoming }: { requests: AccessRequest[]; incoming?: boolean }) {
    const { approve, reject, cancel } = useAccessRequestMutations();
    const [rejecting, setRejecting] = React.useState<AccessRequest | null>(null);
    const [error, setError] = React.useState<unknown>(null);
    const run = (promise: Promise<AccessRequest>, done: (r: AccessRequest) => string) => {
        setError(null);
        promise.then((r) => toast.success(done(r))).catch(setError);
    };
    return (
        <>
            <ErrorBanner error={error} />
            <Table aria-label={incoming ? "Запросы на решении" : "Мои запросы"}>
                <TableHeader>
                    <TableRow>
                        {incoming && <TableHead>Кто просит</TableHead>}
                        <TableHead>Подразделение</TableHead>
                        <TableHead className="w-28">По</TableHead>
                        <TableHead>Зачем</TableHead>
                        <TableHead className="w-36">Статус</TableHead>
                        <TableHead className="w-52" />
                    </TableRow>
                </TableHeader>
                <TableBody>
                    {requests.map((r) => (
                        <TableRow key={r.id} data-testid={`access-request-${r.id}`}>
                            {incoming && (
                                <TableCell>
                                    <div className="font-medium">{r.requestedByName ?? EMPTY}</div>
                                    <div className="text-xs text-muted-foreground">{r.requesterUnitName}</div>
                                </TableCell>
                            )}
                            <TableCell title={r.unitPath}>{r.unitName} и ниже</TableCell>
                            <TableCell className="tabular">{formatDate(r.validTo)}</TableCell>
                            <TableCell>
                                <div>{r.reason}</div>
                                {r.comment && <div className="text-xs text-muted-foreground">Отказ: {r.comment}</div>}
                            </TableCell>
                            <TableCell>
                                <Badge variant={stateTone[r.state]}>{stateLabels[r.state]}</Badge>
                                {r.decidedAt && (
                                    <div className="mt-1 text-xs text-muted-foreground">
                                        {[r.decidedByName, formatMoment(r.decidedAt)].filter(Boolean).join(", ")}
                                    </div>
                                )}
                            </TableCell>
                            <TableCell className="text-right">
                                <div className="flex justify-end gap-1.5">
                                    {r.actions.includes("Reject") && (
                                        <Button size="sm" variant="outline" onClick={() => setRejecting(r)}>
                                            Отклонить
                                        </Button>
                                    )}
                                    {r.actions.includes("Approve") && (
                                        <Button
                                            size="sm"
                                            pending={approve.isPending && approve.variables?.id === r.id}
                                            onClick={() => run(approve.mutateAsync({ id: r.id }), (x) => `Доступ к «${x.unitName}» выдан по ${formatDate(x.validTo)}`)}
                                        >
                                            Одобрить
                                        </Button>
                                    )}
                                    {incoming && r.actions.includes("Reject") && !r.actions.includes("Approve") && (
                                        <span className="self-center text-xs text-muted-foreground">Свой запрос одобряет другой</span>
                                    )}
                                    {r.actions.includes("Cancel") && (
                                        <Button
                                            size="sm"
                                            variant="ghost"
                                            pending={cancel.isPending && cancel.variables?.id === r.id}
                                            onClick={() => run(cancel.mutateAsync({ id: r.id }), (x) => `Запрос доступа к «${x.unitName}» отменён`)}
                                        >
                                            Отменить
                                        </Button>
                                    )}
                                </div>
                            </TableCell>
                        </TableRow>
                    ))}
                </TableBody>
            </Table>
            <RejectDialog
                request={rejecting}
                busy={reject.isPending}
                onCancel={() => setRejecting(null)}
                onConfirm={(comment) =>
                    rejecting &&
                    run(reject.mutateAsync({ id: rejecting.id, data: { comment } }), (x) => (setRejecting(null), `Запрос доступа к «${x.unitName}» отклонён`))
                }
            />
        </>
    );
}

function RejectDialog({
    request,
    busy,
    onCancel,
    onConfirm,
}: {
    request: AccessRequest | null;
    busy: boolean;
    onCancel: () => void;
    onConfirm: (comment: string) => void;
}) {
    const [comment, setComment] = React.useState("");
    React.useEffect(() => setComment(""), [request?.id]);
    return (
        <Dialog open={request !== null} onOpenChange={(o) => !o && onCancel()}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Отклонить запрос доступа?</DialogTitle>
                    <DialogDescription>
                        {request && `${request.requestedByName ?? "Сотрудник"} просит доступ к «${request.unitName}» по ${formatDate(request.validTo)}.`}
                    </DialogDescription>
                </DialogHeader>
                <div className="flex flex-col gap-2">
                    <Label htmlFor="reject-comment">Причина</Label>
                    <Textarea id="reject-comment" value={comment} onChange={(e) => setComment(e.target.value)} />
                </div>
                <DialogFooter>
                    <Button variant="outline" onClick={onCancel}>
                        Отмена
                    </Button>
                    <Button variant="destructive" disabled={busy || comment.trim() === ""} onClick={() => onConfirm(comment.trim())}>
                        Отклонить
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
