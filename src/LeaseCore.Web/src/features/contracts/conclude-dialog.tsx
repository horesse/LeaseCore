import * as React from "react";
import { useNavigate } from "@tanstack/react-router";
import { AlertCircle } from "lucide-react";
import { toast } from "sonner";
import type { ApplicationDto } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Label } from "@/components/ui/label";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { formatMoney, formatNumber, today } from "@/lib/format";
import { scheduleTypeLabels } from "@/features/products/api";
import { useParty } from "@/features/parties/api";
import { complianceLabels } from "@/features/parties/compliance";
import { participantRoleLabels } from "@/features/applications/api";
import { labelOf, useConcludeContract, useConclusionPreview } from "./api";

/**
 * CTR-1, CTR-2 (design «E3 · заключение договора»): a confirmation, since the first revision is final. The number
 * shows with its counter hidden: the counter is taken only when the contract is saved, so numbers have no gaps.
 */
export function ConcludeDialog({ application, open, onOpenChange }: { application: Pick<ApplicationDto, "id" | "clientName" | "document">; open: boolean; onOpenChange: (open: boolean) => void }) {
    const navigate = useNavigate();
    const [signedOn, setSignedOn] = React.useState<string | null>(today());
    const preview = useConclusionPreview(application.id, signedOn, open);
    const conclude = useConcludeContract();
    React.useEffect(() => {
        if (open) {
            setSignedOn(today());
            conclude.reset();
        }
    }, [open]);

    const document = application.document;
    const items = document.items ?? [];
    const cost = items.reduce((sum, i) => sum + (i.cost ?? 0), 0);
    const terms = document.terms;
    const suppliers = [...new Set(items.map((i) => i.supplierId).filter((id): id is number => typeof id === "number"))];
    const problems = preview.data?.problems ?? [];

    const confirm = async () => {
        if (!signedOn) return;
        try {
            const contract = await conclude.mutateAsync({ data: { applicationId: application.id, signedOn } });
            toast.success(`Договор ${contract.number} заключён`);
            onOpenChange(false);
            void navigate({ to: "/contracts/$contractId", params: { contractId: String(contract.id) }, search: { tab: "schedule" } });
        } catch {
            // shown in the dialog
        }
    };

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent className="sm:max-w-[560px]">
                <DialogHeader>
                    <DialogTitle>Заключить договор?</DialogTitle>
                    <DialogDescription>
                        Будет создана первая редакция. В неё скопируются заявление, клиент, участники, предметы и значения справочников на дату подписания. Дальнейшие правки в карточках её не
                        изменят.
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={conclude.error ?? preview.error} />
                {problems.length > 0 && (
                    <div role="alert" className="flex items-start gap-2 rounded-lg border border-amber-200 bg-amber-50 px-3.5 py-2.5 text-[13px] text-amber-900">
                        <AlertCircle className="mt-0.5 size-4 shrink-0" aria-hidden />
                        <span className="flex flex-col gap-0.5">
                            {problems.map((p) => (
                                <span key={p}>{p}</span>
                            ))}
                        </span>
                    </div>
                )}
                <dl className="grid grid-cols-[160px_1fr] items-center gap-x-4 gap-y-3 text-sm">
                    <dt>
                        <Label htmlFor="signed-on">Дата подписания</Label>
                    </dt>
                    <dd>
                        <DateInput id="signed-on" value={signedOn} onValueChange={setSignedOn} />
                    </dd>
                    <dt className="text-muted-foreground">Номер договора</dt>
                    <dd className="flex flex-col">
                        {preview.data ? (
                            <span className="font-mono font-medium" data-testid="number-pattern">
                                {preview.data.numberPattern}
                            </span>
                        ) : (
                            <Skeleton className="h-5 w-40" />
                        )}
                        <span className="text-xs text-muted-foreground">Присвоится при заключении по маске продукта</span>
                    </dd>
                    <dt className="text-muted-foreground">Клиент</dt>
                    <dd>
                        {preview.data?.clientName ?? application.clientName}
                        {preview.data?.clientCompliance && <span className="text-muted-foreground"> · комплаенс {labelOf(complianceLabels, preview.data.clientCompliance)}</span>}
                    </dd>
                    <dt className="text-muted-foreground">Предметы</dt>
                    <dd>
                        {items.length} на {formatMoney(cost)} {terms?.currency}
                        {suppliers.length > 0 && (
                            <span className="text-muted-foreground">
                                {" "}
                                · поставщик{suppliers.length > 1 ? "и" : ""}{" "}
                                {suppliers.map((id, i) => (
                                    <React.Fragment key={id}>
                                        {i > 0 && ", "}
                                        <PartyName id={id} />
                                    </React.Fragment>
                                ))}
                            </span>
                        )}
                    </dd>
                    {(document.participants ?? []).map(
                        (p, i) =>
                            p.partyId && (
                                <React.Fragment key={i}>
                                    <dt className="text-muted-foreground">{p.role ? participantRoleLabels[p.role] : "Участник"}</dt>
                                    <dd>
                                        <PartyName id={p.partyId} />
                                    </dd>
                                </React.Fragment>
                            ),
                    )}
                    <dt className="text-muted-foreground">Условия</dt>
                    <dd>
                        {terms?.currency} · {terms?.termMonths} мес. · аванс {formatNumber(terms?.advancePercent)} %
                        {terms?.scheduleType && ` · ${scheduleTypeLabels[terms.scheduleType].toLowerCase()}`}
                    </dd>
                </dl>
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button disabled={!signedOn || !preview.data || problems.length > 0 || conclude.isPending} onClick={() => void confirm()}>
                        Заключить и построить график
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

function PartyName({ id }: { id: number }) {
    const party = useParty(id);
    return <>{party.data?.displayName ?? "…"}</>;
}
