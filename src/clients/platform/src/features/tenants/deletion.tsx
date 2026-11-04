import * as React from "react";
import { CircleCheck, CircleDashed, CircleX, LoaderCircle, RotateCw } from "lucide-react";
import { toast } from "sonner";
import { useTenantDelete, useTenantRetryDeletion } from "@/api/generated/tenants/tenants";
import type { DeletionDto, TenantCardDto } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { formatDate, formatMoment } from "@/lib/format";
import { actorName } from "@/lib/labels";
import { cn } from "@/lib/utils";

/** What a deletion refreshes: the company's card and the list, the clusters (its database goes) and the journal. */
function useRefresh() {
    const invalidate = useInvalidate();
    return () => invalidate("/api/tenants", "/api/clusters", "/api/overview", "/api/journal");
}

const icons = {
    done: <CircleCheck className="size-5 text-green-600" aria-hidden />,
    running: <LoaderCircle className="size-5 animate-spin text-blue-600" aria-hidden />,
    failed: <CircleX className="size-5 text-red-600" aria-hidden />,
    waiting: <CircleDashed className="size-5 text-muted-foreground" aria-hidden />,
} as Record<string, React.ReactNode>;

/**
 * «Удалить данные сейчас» (docs/platform.md, «Удаление компании»): a closed company's data goes before its keeping ends.
 * The code of the company confirms it, as nothing brings the data back.
 */
export function DeleteTenantDialog({ tenant, open, onOpenChange }: { tenant: TenantCardDto; open: boolean; onOpenChange: (open: boolean) => void }) {
    const refresh = useRefresh();
    const remove = useTenantDelete({ mutation: { onSuccess: refresh } });
    const [confirm, setConfirm] = React.useState("");
    const error = remove.error?.fieldErrors.confirm;

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent className="w-[560px]">
                <DialogHeader>
                    <DialogTitle>Удалить данные {tenant.name}?</DialogTitle>
                    <DialogDescription>
                        Удалятся база <span className="font-mono">{tenant.database}</span>, файлы, индекс договоров, права доступа и учётные записи сотрудников, которые не
                        работают в других компаниях. Резервные копии уйдут по сроку хранения. В платформе останутся название, счета и журнал. Вернуть данные будет нельзя.
                        {tenant.dataKeptUntil && <> Без этого платформа удалит их сама после {formatDate(tenant.dataKeptUntil)}.</>}
                    </DialogDescription>
                </DialogHeader>
                <form
                    id="delete-tenant-form"
                    onSubmit={(e) => {
                        e.preventDefault();
                        remove.mutate(
                            { id: tenant.id, data: { confirm: confirm.trim() } },
                            {
                                onSuccess: () => {
                                    toast.success(`${tenant.name}: удаление данных началось`);
                                    onOpenChange(false);
                                },
                            },
                        );
                    }}
                >
                    <Field
                        label="Код компании"
                        htmlFor="delete-tenant-confirm"
                        hint={
                            <>
                                Введите <span className="font-mono">{tenant.id}</span>, чтобы подтвердить.
                            </>
                        }
                        error={error}
                    >
                        <Input
                            id="delete-tenant-confirm"
                            className="font-mono"
                            autoComplete="off"
                            value={confirm}
                            onChange={(e) => setConfirm(e.target.value)}
                            maxLength={30}
                            autoFocus
                        />
                    </Field>
                </form>
                <ErrorBanner error={remove.error && !error ? remove.error : null} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="delete-tenant-form" variant="destructive" disabled={confirm.trim() !== tenant.id} pending={remove.isPending}>
                        Удалить данные
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** The deletion's steps on the company's card: a failed one shows its error and «Повторить шаг». */
export function DeletionProgress({ tenantId, deletion, canRetry }: { tenantId: string; deletion: DeletionDto; canRetry: boolean }) {
    const refresh = useRefresh();
    const retry = useTenantRetryDeletion({ mutation: { onSuccess: refresh } });
    const done = deletion.step === "Done";

    return (
        <section className="flex flex-col rounded-xl border bg-card" aria-label="Удаление данных">
            <header className="flex h-12 items-center justify-between border-b px-5">
                <h2 className="text-sm font-semibold">{done ? "Данные удалены" : "Удаление данных"}</h2>
                <span className="text-xs text-muted-foreground">
                    {actorName(deletion.startedBy)} · {formatMoment(deletion.startedAt)}
                </span>
            </header>
            <p className="border-b px-5 py-3 text-[13px]">
                {deletion.why}
                {done && (
                    <span className="text-muted-foreground">
                        {" "}
                        · баз удалено: {deletion.databases.length}, учётных записей: {deletion.accounts}
                    </span>
                )}
            </p>
            {!done && (
                <ol className="flex flex-col" aria-label="Шаги удаления">
                    {deletion.steps.map((s, i) => (
                        <li key={s.step} data-state={s.state} className="flex items-start gap-3 border-b px-5 py-3 last:border-0">
                            {icons[s.state] ?? icons.waiting}
                            <div className="flex min-w-0 grow flex-col gap-0.5">
                                <span className="text-[13.5px] font-medium">
                                    {i + 1}. {s.title}
                                </span>
                                {s.state === "failed" && <span className={cn("text-xs text-destructive")}>{deletion.error}</span>}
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
            )}
            {retry.error && (
                <div className="px-5 py-3">
                    <ErrorBanner error={retry.error} />
                </div>
            )}
        </section>
    );
}
