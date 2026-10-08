import { useNotificationMarkAllRead, useNotificationMarkRead } from "@/api/generated/notifications/notifications";
import { useInvalidate } from "@/api/query";

/** CMN-4: marks one notification or all of them read and refreshes the bell. */
export function useMarkRead() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => void invalidate("/api/notifications") };
    return { one: useNotificationMarkRead({ mutation }), all: useNotificationMarkAllRead({ mutation }) };
}
