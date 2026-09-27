import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { get, post } from "@/api/client";

export type NotificationKind = "ApplicationUnderReview" | "Overdue";

export interface AppNotification {
    id: number;
    kind: NotificationKind;
    title: string;
    text: string;
    /** Where a click leads, e.g. /applications/12. */
    link: string;
    createdAt: string;
    read: boolean;
}

/** CMN-4: the latest notifications and how many are unread; asked again every half a minute. */
export function useNotifications(enabled: boolean) {
    return useQuery({
        queryKey: ["notifications"],
        queryFn: () => get<{ items: AppNotification[]; unread: number }>("/api/notifications"),
        refetchInterval: 30_000,
        enabled,
    });
}

export function useMarkRead() {
    const client = useQueryClient();
    const invalidate = () => void client.invalidateQueries({ queryKey: ["notifications"] });
    return {
        one: useMutation({ mutationFn: (id: number) => post<void>(`/api/notifications/${id}/read`), onSuccess: invalidate }),
        all: useMutation({ mutationFn: () => post<void>("/api/notifications/read"), onSuccess: invalidate }),
    };
}
