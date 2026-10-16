import * as React from "react";
import { useNavigate } from "@tanstack/react-router";
import { AlertTriangle, Bell, FileClock, AlarmClock, CircleX, FileWarning, ShieldCheck } from "lucide-react";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { formatMoment } from "@/lib/format";
import { cn } from "@/lib/utils";
import type { NotificationKind, NotificationView as AppNotification } from "@/api/generated/model";
import { useNotificationList } from "@/api/generated/notifications/notifications";
import { useMarkRead } from "./api";

const kinds: Record<NotificationKind, { Icon: typeof Bell; tone: string }> = {
    ApplicationUnderReview: { Icon: FileClock, tone: "text-zinc-500" },
    Overdue: { Icon: AlertTriangle, tone: "text-amber-600" },
    DealReminder: { Icon: AlarmClock, tone: "text-amber-600" },
    DealClosed: { Icon: CircleX, tone: "text-red-600" },
    ComplianceRequested: { Icon: ShieldCheck, tone: "text-zinc-500" },
    PowerOfAttorneyExpiring: { Icon: FileWarning, tone: "text-amber-600" },
};

/** CMN-4: the bell in the header: unread count, the latest twenty, a click opens the record and marks it read. */
export function NotificationBell() {
    const [open, setOpen] = React.useState(false);
    // The latest notifications and how many are unread; asked again every half a minute.
    const notifications = useNotificationList({ query: { refetchInterval: 30_000 } });
    const mark = useMarkRead();
    const navigate = useNavigate();
    const unread = notifications.data?.unread ?? 0;
    const items = notifications.data?.items ?? [];

    const openItem = (n: AppNotification) => {
        if (!n.read) mark.one.mutate({ id: n.id });
        setOpen(false);
        void navigate({ href: n.link });
    };

    return (
        <Popover open={open} onOpenChange={setOpen}>
            <PopoverTrigger
                data-testid="notifications"
                aria-label={unread > 0 ? `Уведомления: непрочитанных ${unread}` : "Уведомления"}
                className="relative flex size-9 items-center justify-center rounded-lg text-zinc-600 outline-none hover:bg-accent hover:text-foreground focus-visible:ring-[3px] focus-visible:ring-ring/50 data-[state=open]:bg-accent"
            >
                <Bell className="size-[18px]" aria-hidden />
                {unread > 0 && (
                    <span
                        data-testid="notifications-unread"
                        className="absolute top-1 right-1 flex h-4 min-w-4 ring-2 ring-card items-center justify-center rounded-full bg-orange-600 px-1 text-[10px] font-semibold leading-none text-white tabular-nums"
                    >
                        {unread > 99 ? "99+" : unread}
                    </span>
                )}
            </PopoverTrigger>
            <PopoverContent align="end" className="w-[380px] p-0">
                <div className="flex items-center justify-between border-b px-3 py-2.5">
                    <span className="text-sm font-semibold">Уведомления</span>
                    {unread > 0 && (
                        <button type="button" className="text-xs text-muted-foreground hover:text-foreground hover:underline" onClick={() => mark.all.mutate()}>
                            Прочитать все
                        </button>
                    )}
                </div>
                {items.length === 0 ? (
                    <p className="px-3 py-6 text-center text-sm text-muted-foreground">Новых событий нет</p>
                ) : (
                    <ul className="max-h-[420px] overflow-auto">
                        {items.map((n) => {
                            const { Icon, tone } = kinds[n.kind] ?? kinds.ApplicationUnderReview;
                            return (
                                <li key={n.id} className="border-b last:border-b-0">
                                    <button
                                        type="button"
                                        data-testid="notification"
                                        onClick={() => openItem(n)}
                                        className={cn("flex w-full gap-3 px-3 py-2.5 text-left hover:bg-zinc-50", !n.read && "bg-orange-50/60")}
                                    >
                                        <Icon className={cn("mt-0.5 size-4 shrink-0", tone)} aria-hidden />
                                        <span className="flex min-w-0 flex-col gap-0.5">
                                            <span className={cn("text-sm", !n.read && "font-medium")}>{n.title}</span>
                                            <span className="truncate text-xs text-muted-foreground">{n.text}</span>
                                            <span className="text-xs text-muted-foreground">{formatMoment(n.createdAt)}</span>
                                        </span>
                                    </button>
                                </li>
                            );
                        })}
                    </ul>
                )}
            </PopoverContent>
        </Popover>
    );
}
