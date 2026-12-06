import * as React from "react";
import { Copy } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";
import type { ContractPaymentMethods, ResolvedPaymentMethod } from "@/api/generated/model";
import { formatIban } from "./api";

const tabLabel = (m: ResolvedPaymentMethod) =>
    m.method.title ?? (m.method.kind === "Erip" ? "ЕРИП" : `Перевод в ${m.method.currency}`);

/**
 * PRD-8: «Как оплатить» a contract: what the client is offered, each value one click from the clipboard. The same card
 * is the product's «Так увидит клиент» and, later, the portal's.
 */
export function HowToPay({ payment, className }: { payment: ContractPaymentMethods; className?: string }) {
    const offered = payment.methods.filter((m) => !m.excluded);
    const [index, setIndex] = React.useState(0);
    const current = offered[Math.min(index, offered.length - 1)];

    return (
        <section aria-label="Как оплатить" className={cn("flex flex-col gap-3 border bg-card p-4 text-[13px]", className)}>
            <div className="flex flex-col gap-0.5">
                <h2 className="text-sm font-semibold">Как оплатить</h2>
                <span className="text-xs text-muted-foreground">
                    Договор в {payment.currency}
                    {payment.sourceUnitName && ` · способы «${payment.sourceUnitName}»`}
                </span>
            </div>
            {!current ? (
                <span className="text-muted-foreground">Способы оплаты не настроены: их задаёт подразделение договора в «Оргструктуре».</span>
            ) : (
                <>
                    {offered.length > 1 && (
                        <div role="tablist" aria-label="Способ оплаты" className="flex flex-wrap gap-1 bg-zinc-100 p-1">
                            {offered.map((m, i) => (
                                <button
                                    key={i}
                                    type="button"
                                    role="tab"
                                    aria-selected={m === current}
                                    onClick={() => setIndex(i)}
                                    className={cn("h-7 grow px-2 text-xs", m === current ? "bg-background font-medium " : "text-zinc-600 hover:text-foreground")}
                                >
                                    {tabLabel(m)}
                                </button>
                            ))}
                        </div>
                    )}
                    <dl className="flex flex-col gap-2">
                        {current.method.kind === "Erip" ? (
                            <>
                                <Value label="Путь в дереве ЕРИП" value={current.method.eripPath ?? ""} />
                                <Value label="Код услуги" value={current.method.eripServiceCode ?? ""} mono />
                                <Value label="Номер договора" value={payment.number} mono />
                            </>
                        ) : (
                            <>
                                <Value label="Получатель" value={`${payment.recipient ?? ""}, УНП ${payment.recipientUnp ?? ""}`} />
                                <Value label={`Счёт в ${current.method.currency}`} value={formatIban(current.method.account)} copy={current.method.account ?? ""} mono />
                                <Value label="Банк" value={`${current.method.bankName}, БИК ${current.method.bic}`} />
                                <Value label="Назначение платежа" value={payment.purpose} />
                            </>
                        )}
                    </dl>
                    {current.method.currency !== payment.currency && (
                        <span className="text-xs leading-relaxed text-zinc-600">
                            Платёж в {current.method.currency} пересчитаем в {payment.currency} по курсу НБ РБ на день поступления.
                        </span>
                    )}
                </>
            )}
        </section>
    );
}

function Value({ label, value, copy, mono = false }: { label: string; value: string; copy?: string; mono?: boolean }) {
    const toast = useToast();
    return (
        <div className="flex items-start gap-2">
            <div className="flex min-w-0 grow flex-col gap-0.5">
                <dt className="text-xs text-muted-foreground">{label}</dt>
                <dd className={cn("break-words", mono && "font-mono text-xs")}>{value}</dd>
            </div>
            <Button
                variant="ghost"
                size="icon"
                className="size-7 shrink-0 text-zinc-500"
                aria-label={`Скопировать: ${label}`}
                onClick={() => void navigator.clipboard?.writeText(copy ?? value).then(() => toast.success(`${label}: скопировано`))}
            >
                <Copy />
            </Button>
        </div>
    );
}
