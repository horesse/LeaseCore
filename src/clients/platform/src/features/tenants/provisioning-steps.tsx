import { CircleCheck, CircleDashed, CircleX, LoaderCircle, RotateCw } from "lucide-react";
import { toast } from "sonner";
import { useTenantRetryProvisioning } from "@/api/generated/tenants/tenants";
import type { ProvisioningDto } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Button } from "@/components/ui/button";
import { formatMoment } from "@/lib/format";
import { cn } from "@/lib/utils";

const icons = {
    done: <CircleCheck className="size-5 text-green-600" aria-hidden />,
    running: <LoaderCircle className="size-5 animate-spin text-blue-600" aria-hidden />,
    failed: <CircleX className="size-5 text-red-600" aria-hidden />,
    waiting: <CircleDashed className="size-5 text-muted-foreground" aria-hidden />,
} as Record<string, React.ReactNode>;

const states: Record<string, string> = { done: "Готово", running: "Выполняется", failed: "Ошибка", waiting: "Ждёт" };

/** The saga's steps (docs/platform.md, «Подготовка компании»): a failed one shows its error and «Повторить шаг». */
export function ProvisioningSteps({ tenantId, provisioning, canRetry }: { tenantId: string; provisioning: ProvisioningDto; canRetry: boolean }) {
    const invalidate = useInvalidate();
    const retry = useTenantRetryProvisioning({ mutation: { onSuccess: () => invalidate("/api/tenants", "/api/journal", "/api/overview") } });
    const finished = provisioning.step === "Done";

    return (
        <div className="flex flex-col gap-4">
            <ol className="flex flex-col rounded-xl border bg-card" aria-label="Шаги подготовки">
                {provisioning.steps.map((s, i) => (
                    <li key={s.step} data-state={s.state} className="flex items-start gap-3 border-b px-5 py-3.5 last:border-0">
                        {icons[s.state] ?? icons.waiting}
                        <div className="flex min-w-0 grow flex-col gap-0.5">
                            <span className="text-[13.5px] font-medium">
                                {i + 1}. {s.title}
                            </span>
                            <span className={cn("text-xs", s.state === "failed" ? "text-destructive" : "text-muted-foreground")}>
                                {s.state === "failed" ? provisioning.error : states[s.state]}
                            </span>
                        </div>
                        {s.state === "failed" && canRetry && (
                            <Button
                                size="sm"
                                variant="outline"
                                pending={retry.isPending}
                                onClick={() => retry.mutate({ id: tenantId }, { onSuccess: () => toast.success("Шаг запущен снова") })}
                            >
                                <RotateCw aria-hidden />
                                Повторить шаг
                            </Button>
                        )}
                    </li>
                ))}
            </ol>
            <ErrorBanner error={retry.error} />
            <p className="text-xs text-muted-foreground">
                Начата {formatMoment(provisioning.startedAt)}
                {finished && provisioning.finishedAt ? `, закончена ${formatMoment(provisioning.finishedAt)}` : `, обновлена ${formatMoment(provisioning.updatedAt)}`}
                {provisioning.retries > 0 && ` · повторов: ${provisioning.retries}`}. Каждый шаг можно повторить без вреда.
            </p>
        </div>
    );
}
