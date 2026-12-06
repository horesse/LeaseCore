import * as React from "react";
import { useNavigate } from "@tanstack/react-router";
import { AlertTriangle, Bell, FileClock, AlarmClock, CircleX, FileWarning, ShieldCheck } from "lucide-react";
import { Badge, Button, Popover } from "antd";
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

    const content = (
        <div className="w-[360px]">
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
                            const { tone } = kinds[n.kind] ?? kinds.ApplicationUnderReview;
                            return (
                                <li key={n.id} className="border-b last:border-b-0">
                                    <button
                                        type="button"
                                        data-testid="notification"
                                        onClick={() => openItem(n)}
                                        className={cn("flex w-full gap-3 px-3 py-2.5 text-left hover:bg-zinc-50", !n.read && "bg-accent")}
                                    >
                                        <span className={cn("mt-1.5 size-2 shrink-0 bg-current", tone)} aria-hidden />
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
        </div>
    );
    return (
        <Popover open={open} onOpenChange={setOpen} trigger="click" placement="bottomRight" content={content}>
            <Button className="aegis-header-button" type="text" data-testid="notifications" aria-expanded={open}
                aria-label={unread > 0 ? `Уведомления: непрочитанных ${unread}` : "Уведомления"}
                ><Badge count={unread > 0 ? <span className="aegis-unread-count mono" data-testid="notifications-unread">{unread > 99 ? "99+" : unread}</span> : 0}
                    offset={[3, -1]}><Bell size={17} aria-hidden /></Badge></Button>
        </Popover>
    );
}
