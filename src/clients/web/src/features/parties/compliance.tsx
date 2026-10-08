import * as React from "react";
import { useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { getComplianceGetQueryKey, useComplianceDecide, useComplianceGet } from "@/api/generated/parties/parties";
import type { ComplianceDto, ComplianceStatus } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Label } from "@/components/ui/label";
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Textarea } from "@/components/ui/textarea";
import { ErrorBanner } from "@/components/common/error-banner";
import { formatMoment } from "@/lib/format";
import { cn } from "@/lib/utils";

export const complianceLabels: Record<ComplianceStatus, string> = {
    NotChecked: "не проверен",
    Approved: "одобрен",
    ManualReview: "на ручной проверке",
    Rejected: "отклонён",
};

/** A status as the API answers it: «***» without pii.read (ORG-9). */
export type MaskedComplianceStatus = ComplianceDto["status"];

/** The status's label; a masked one is shown as it came. */
export const complianceLabel = (status: MaskedComplianceStatus) => (status === "***" ? status : complianceLabels[status]);

/** PER-6: the client's status, shown next to the client wherever a decision depends on it. */
export function ComplianceBadge({ status }: { status: MaskedComplianceStatus }) {
    const variant = status === "Approved" ? "success" : status === "Rejected" ? "outline" : status === "ManualReview" ? "warning" : "secondary";
    return (
        <Badge variant={variant} data-testid="compliance-status" className={cn(status === "Rejected" && "border-red-200 bg-red-50 text-red-800")}>
            Комплаенс: {complianceLabel(status)}
        </Badge>
    );
}

export function useCompliance(partyId: number | undefined, enabled = true) {
    return useComplianceGet(partyId ?? 0, { query: { enabled: enabled && partyId !== undefined } });
}

const options: { status: ComplianceStatus; label: string; hint: string }[] = [
    { status: "Approved", label: "Одобрен", hint: "Можно заключать договоры" },
    { status: "ManualReview", label: "На ручной проверке", hint: "Нужны дополнительные документы" },
    { status: "Rejected", label: "Отклонён", hint: "Договоры с клиентом не заключаются" },
];

/**
 * PER-6: the compliance officer's decision on a client (design «E3 · комплаенс-проверка»): a side panel, since the
 * decision is short and the application or card stays visible behind it. The status belongs to the client.
 */
export function CompliancePanel({
    partyId,
    partyName,
    open,
    onOpenChange,
}: {
    partyId: number;
    partyName: string;
    open: boolean;
    onOpenChange: (open: boolean) => void;
}) {
    const client = useQueryClient();
    const invalidate = useInvalidate();
    const compliance = useCompliance(partyId, open);
    const [status, setStatus] = React.useState<ComplianceStatus>("Approved");
    const [comment, setComment] = React.useState("");
    React.useEffect(() => {
        if (open) {
            setStatus("Approved");
            setComment("");
            decide.reset();
        }
    }, [open]);

    const decide = useComplianceDecide({
        mutation: {
            onSuccess: (result, { id }) => {
                client.setQueryData(getComplianceGetQueryKey(id), result);
                // The status shows on the party, its contracts and the contract register.
                void invalidate("/api/parties", "/api/contracts", "/api/search");
                toast.success(`Комплаенс: ${complianceLabel(result.status)}`);
                onOpenChange(false);
            },
        },
    });
    const needsReason = status !== "Approved" && comment.trim() === "";

    return (
        <Sheet open={open} onOpenChange={onOpenChange}>
            <SheetContent aria-describedby="compliance-description">
                <SheetHeader>
                    <SheetTitle>Комплаенс-проверка</SheetTitle>
                    <SheetDescription id="compliance-description">{partyName} · статус клиента, не заявления</SheetDescription>
                </SheetHeader>
                <SheetBody>
                    <ErrorBanner error={decide.error ?? compliance.error} />
                    <fieldset className="flex flex-col gap-2">
                        <legend className="pb-2 text-sm font-medium">Решение</legend>
                        {options.map((o) => (
                            <label
                                key={o.status}
                                className={cn(
                                    "flex cursor-pointer items-center gap-3 rounded-lg border px-3.5 py-3",
                                    status === o.status ? "border-zinc-900 ring-1 ring-zinc-900" : "border-zinc-200",
                                )}
                            >
                                <input type="radio" name="compliance" className="size-4 accent-zinc-900" checked={status === o.status} onChange={() => setStatus(o.status)} />
                                <span className="flex flex-col">
                                    <span className="text-sm font-medium">{o.label}</span>
                                    <span className="text-xs text-muted-foreground">{o.hint}</span>
                                </span>
                            </label>
                        ))}
                    </fieldset>
                    <div className="flex flex-col gap-2">
                        <Label htmlFor="compliance-comment">Комментарий{status === "Approved" ? "" : " (обязателен)"}</Label>
                        <Textarea id="compliance-comment" rows={3} value={comment} onChange={(e) => setComment(e.target.value)} />
                    </div>
                    <div className="flex flex-col gap-2">
                        <span className="text-sm font-medium">История решений</span>
                        {!compliance.data ? (
                            <Skeleton className="h-16" />
                        ) : (
                            <ol className="flex flex-col gap-2.5 text-[13px]" aria-label="История решений">
                                {compliance.data.decisions.map((d) => (
                                    <li key={d.id} className="flex flex-col gap-0.5 border-l-2 pl-3">
                                        <span>
                                            <span className="tabular text-muted-foreground">{formatMoment(d.decidedAt)}</span> · <b className="font-medium">{complianceLabel(d.status)}</b>
                                            {d.decidedByName && <span className="text-muted-foreground"> · {d.decidedByName}</span>}
                                        </span>
                                        {d.comment && <span className="text-zinc-700">{d.comment}</span>}
                                    </li>
                                ))}
                                <li className="border-l-2 pl-3 text-muted-foreground">Создан: не проверен</li>
                            </ol>
                        )}
                    </div>
                </SheetBody>
                <SheetFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button disabled={decide.isPending || needsReason} title={needsReason ? "Укажите причину" : undefined} onClick={() => decide.mutate({ id: partyId, data: { status, comment: comment.trim() || null } })}>
                        Сохранить решение
                    </Button>
                </SheetFooter>
            </SheetContent>
        </Sheet>
    );
}
