import * as React from "react";
import { useNavigate } from "@tanstack/react-router";
import { AlertTriangle, Bell, FileClock } from "lucide-react";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { formatMoment } from "@/lib/format";
import { cn } from "@/lib/utils";
import { useMarkRead, useNotifications, type AppNotification } from "./api";

/** CMN-4: the bell next to the logo: unread count, the latest twenty, a click opens the record and marks it read. */
export function NotificationBell() {
    const [open, setOpen] = React.useState(false);
    const notifications = useNotifications(true);
    const mark = useMarkRead();
    const navigate = useNavigate();
    const unread = notifications.data?.unread ?? 0;
    const items = notifications.data?.items ?? [];

    const openItem = (n: AppNotification) => {
        if (!n.read) mark.one.mutate(n.id);
        setOpen(false);
        void navigate({ href: n.link });
    };

    return (
        <Popover open={open} onOpenChange={setOpen}>
            <PopoverTrigger
                data-testid="notifications"
                aria-label={unread > 0 ? `Уведомления: непрочитанных ${unread}` : "Уведомления"}
                className="relative flex size-8 items-center justify-center rounded-md text-zinc-700 outline-none hover:bg-zinc-100 focus-visible:ring-[3px] focus-visible:ring-ring/50 data-[state=open]:bg-zinc-100"
            >
                <Bell className="size-4" aria-hidden />
                {unread > 0 && (
                    <span
                        data-testid="notifications-unread"
                        className="absolute -top-0.5 -right-0.5 flex h-4 min-w-4 items-center justify-center rounded-full bg-orange-600 px-1 text-[10px] font-semibold leading-none text-white tabular-nums"
                    >
                        {unread > 99 ? "99+" : unread}
                    </span>
                )}
            </PopoverTrigger>
            <PopoverContent align="start" className="w-[360px] p-0">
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
                            const Icon = n.kind === "Overdue" ? AlertTriangle : FileClock;
                            return (
                                <li key={n.id} className="border-b last:border-b-0">
                                    <button
                                        type="button"
                                        data-testid="notification"
                                        onClick={() => openItem(n)}
                                        className={cn("flex w-full gap-3 px-3 py-2.5 text-left hover:bg-zinc-50", !n.read && "bg-orange-50/60")}
                                    >
                                        <Icon className={cn("mt-0.5 size-4 shrink-0", n.kind === "Overdue" ? "text-amber-600" : "text-zinc-500")} aria-hidden />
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
