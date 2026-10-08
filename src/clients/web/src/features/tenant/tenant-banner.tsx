import { useEffect, useState } from "react";
import { AlertTriangle, Lock, X } from "lucide-react";
import { tenantEvents } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { useSession } from "@/lib/session";
import { useTenant } from "./tenant-gate";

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

    if (tenant?.status === "Suspended") {
        return (
            <div role="status" className="flex items-start gap-3 border-b border-red-200 bg-red-50 px-8 py-3 text-[13px] text-red-800 dark:border-red-900 dark:bg-red-950 dark:text-red-200">
                <Lock className="mt-0.5 size-4 shrink-0" aria-hidden />
                <div className="flex flex-col gap-0.5">
                    <span className="font-medium">Работа приостановлена, доступен только просмотр.</span>
                    <span>{tenant.reason ? `${tenant.reason}. ` : ""}Изменения, письма клиентам и фоновые задачи стоят. Чтение, поиск, выгрузки и печать работают.</span>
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
            <div role="status" className="flex items-start gap-3 border-b border-amber-200 bg-amber-50 px-8 py-3 text-[13px] text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">
                <AlertTriangle className="mt-0.5 size-4 shrink-0" aria-hidden />
                <span className="grow">
                    <span className="font-medium">Подписка не оплачена.</span> {tenant.reason ? `${tenant.reason}. ` : ""}Если не оплатить счёт, работа компании будет приостановлена и
                    останется только просмотр.
                </span>
                <Button variant="ghost" size="icon" className="-my-1 size-7" aria-label="Скрыть на сутки" onClick={hide}>
                    <X className="size-4" aria-hidden />
                </Button>
            </div>
        );
    }

    return null;
}

/** X3: a write met 423 TENANT_READ_ONLY. Says why nothing was saved, once per refusal. */
export function ReadOnlyDialog() {
    const [open, setOpen] = useState(false);
    const { data: tenant } = useTenant();

    useEffect(() => {
        const show = () => setOpen(true);
        tenantEvents.addEventListener("read-only", show);
        return () => tenantEvents.removeEventListener("read-only", show);
    }, []);

    return (
        <Dialog open={open} onOpenChange={setOpen}>
            <DialogContent role="alertdialog" className="sm:max-w-md">
                <DialogHeader>
                    <DialogTitle>Изменения недоступны</DialogTitle>
                    <DialogDescription>
                        Работа {tenant ? `«${tenant.name}» ` : ""}приостановлена{tenant?.reason ? `: ${tenant.reason.toLowerCase()}` : ""}. Запись можно посмотреть, но сохранить нельзя.
                        Обратитесь к администратору вашей компании.
                    </DialogDescription>
                </DialogHeader>
                <DialogFooter>
                    <Button onClick={() => setOpen(false)}>Понятно</Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
