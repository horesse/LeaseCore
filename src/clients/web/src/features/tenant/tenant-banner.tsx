import { useEffect, useState } from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { toast } from "sonner";
import { useQueryClient } from "@tanstack/react-query";
import { AlertTriangle, Gauge, Lock, Wrench, X } from "lucide-react";
import { tenantEvents, type Problem } from "@/api/client";
import { getTenantGetTenantQueryKey, useTenantGetSubscription } from "@/api/generated/account/account";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { useSession } from "@/lib/session";
import { useTenant } from "./tenant-gate";
import { tightQuotas } from "./plan-page";

const graceKey = "leasecore.grace.hidden";
const day = 24 * 60 * 60 * 1000;

/** The administrator hid the reminder; it comes back a day later. */
function graceHidden(): boolean {
    try {
        const until = Number(localStorage.getItem(graceKey));
        return Number.isFinite(until) && until > Date.now();
    } catch {
        return false;
    }
}

/**
 * The strip under the header about the company's subscription (X3 of the design): red for everyone while the company
 * is suspended and reads only; yellow in the grace period for the administrators, who may hide it for a day.
 */
export function TenantBanner() {
    const { data: tenant } = useTenant();
    const { isAdmin } = useSession();
    const [hidden, setHidden] = useState(graceHidden);

    if (tenant?.maintenance) {
        return (
            <div
                role="status"
                className="flex items-start gap-3 border-b border-sky-200 bg-sky-50 px-8 py-3 text-[13px] text-sky-900 dark:border-sky-900 dark:bg-sky-950 dark:text-sky-200"
            >
                <Wrench className="mt-0.5 size-4 shrink-0" aria-hidden />
                <div className="flex flex-col gap-0.5">
                    <span className="font-medium">Идёт обслуживание, доступен только просмотр.</span>
                    <span>{tenant.maintenance}</span>
                </div>
            </div>
        );
    }

    if (tenant?.status === "Suspended") {
        return (
            <div
                role="status"
                className="flex items-start gap-3 border-b border-red-200 bg-red-50 px-8 py-3 text-[13px] text-red-800 dark:border-red-900 dark:bg-red-950 dark:text-red-200"
            >
                <Lock className="mt-0.5 size-4 shrink-0" aria-hidden />
                <div className="flex flex-col gap-0.5">
                    <span className="font-medium">Работа приостановлена, доступен только просмотр.</span>
                    <span>
                        {tenant.reason ? `${tenant.reason}. ` : ""}Изменения, письма клиентам и фоновые задачи стоят. Чтение, поиск, выгрузки и печать работают.
                    </span>
                </div>
            </div>
        );
    }

    if (tenant?.status === "Grace" && isAdmin && !hidden) {
        const hide = () => {
            try {
                localStorage.setItem(graceKey, String(Date.now() + day));
            } catch {
                // Hidden until the page is reloaded.
            }
            setHidden(true);
        };
        return (
            <div
                role="status"
                className="flex items-start gap-3 border-b border-amber-200 bg-amber-50 px-8 py-3 text-[13px] text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200"
            >
                <AlertTriangle className="mt-0.5 size-4 shrink-0" aria-hidden />
                <span className="grow">
                    <span className="font-medium">Подписка не оплачена.</span> {tenant.reason ? `${tenant.reason}. ` : ""}Если не оплатить счёт, работа компании
                    будет приостановлена и останется только просмотр.
                </span>
                <Button variant="ghost" size="icon" className="-my-1 size-7" aria-label="Скрыть на сутки" onClick={hide}>
                    <X className="size-4" aria-hidden />
                </Button>
            </div>
        );
    }

    return null;
}

/**
 * X3: a write met 423 TENANT_READ_ONLY. Says why nothing was saved, once per refusal. A write that met the maintenance
 * (423 TENANT_MAINTENANCE) says it with the platform's words and asks the company again, so the strip shows.
 */
export function ReadOnlyDialog() {
    const [open, setOpen] = useState(false);
    const [maintenance, setMaintenance] = useState<string | null>(null);
    const { data: tenant } = useTenant();
    const queryClient = useQueryClient();

    useEffect(() => {
        const show = () => {
            setMaintenance(null);
            setOpen(true);
        };
        const wait = (e: Event) => {
            setMaintenance((e as CustomEvent<Problem>).detail?.detail ?? "Изменения снова станут доступны через несколько минут.");
            setOpen(true);
            void queryClient.invalidateQueries({ queryKey: getTenantGetTenantQueryKey() });
        };
        tenantEvents.addEventListener("read-only", show);
        tenantEvents.addEventListener("maintenance", wait);
        return () => {
            tenantEvents.removeEventListener("read-only", show);
            tenantEvents.removeEventListener("maintenance", wait);
        };
    }, [queryClient]);

    if (maintenance) {
        return (
            <Dialog open={open} onOpenChange={setOpen}>
                <DialogContent role="alertdialog" className="sm:max-w-md">
                    <DialogHeader>
                        <DialogTitle>Идёт обслуживание</DialogTitle>
                        <DialogDescription>{maintenance} Изменение не сохранено: повторите его, когда обслуживание закончится.</DialogDescription>
                    </DialogHeader>
                    <DialogFooter>
                        <Button onClick={() => setOpen(false)}>Понятно</Button>
                    </DialogFooter>
                </DialogContent>
            </Dialog>
        );
    }

    return (
        <Dialog open={open} onOpenChange={setOpen}>
            <DialogContent role="alertdialog" className="sm:max-w-md">
                <DialogHeader>
                    <DialogTitle>Изменения недоступны</DialogTitle>
                    <DialogDescription>
                        Работа {tenant ? `«${tenant.name}» ` : ""}приостановлена
                        {tenant?.reason ? `: ${tenant.reason.toLowerCase()}` : ""}. Запись можно посмотреть, но сохранить нельзя. Обратитесь к администратору
                        вашей компании.
                    </DialogDescription>
                </DialogHeader>
                <DialogFooter>
                    <Button onClick={() => setOpen(false)}>Понятно</Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/**
 * The administrator's strip when the company is about to stop at a limit of its plan (95% of a hard or soft quota):
 * hiring, a new contract, a file or a print will be refused soon.
 */
export function QuotaBanner() {
    const { isAdmin } = useSession();
    const { data: tenant } = useTenant();
    const subscription = useTenantGetSubscription({
        query: {
            enabled: isAdmin && tenant?.status !== "Suspended",
            staleTime: 10 * 60 * 1000,
            retry: false,
        },
    });
    const tight = tightQuotas(subscription.data?.quotas ?? [], 95);
    if (!isAdmin || tight.length === 0) return null;
    return (
        <div
            role="status"
            className="flex items-start gap-3 border-b border-amber-200 bg-amber-50 px-8 py-3 text-[13px] text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200"
        >
            <Gauge className="mt-0.5 size-4 shrink-0" aria-hidden />
            <span className="grow">
                <span className="font-medium">Компания почти упёрлась в тариф:</span> {tight.map((q) => `${q.name.toLowerCase()} ${q.percent}%`).join(", ")}. На
                лимите новое перестанет создаваться.{" "}
                <Link to="/admin/plan" className="font-medium underline">
                    Тариф и лимиты
                </Link>
            </span>
        </div>
    );
}

/** A write met 422 QUOTA_EXCEEDED: the form shows the message; the administrator also gets the way to the plan. */
export function QuotaExceededToast() {
    const { isAdmin } = useSession();
    const navigate = useNavigate();

    useEffect(() => {
        const show = (e: Event) => {
            if (!isAdmin) return;
            const problem = (e as CustomEvent<Problem>).detail;
            toast.warning("Достигнут лимит тарифа", {
                id: "quota-exceeded",
                description: problem?.detail,
                action: {
                    label: "Тариф и лимиты",
                    onClick: () => void navigate({ to: "/admin/plan" }),
                },
            });
        };
        tenantEvents.addEventListener("quota-exceeded", show);
        return () => tenantEvents.removeEventListener("quota-exceeded", show);
    }, [isAdmin, navigate]);

    return null;
}
