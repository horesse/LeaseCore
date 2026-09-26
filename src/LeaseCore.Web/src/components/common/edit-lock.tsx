import * as React from "react";
import { useQueryClient } from "@tanstack/react-query";
import { Lock } from "lucide-react";
import { del, post } from "@/api/client";
import { Button } from "@/components/ui/button";

export interface EditLockState {
    holderName: string;
    acquiredAt: string;
    expiresAt: string;
    /** The current user holds it. */
    mine: boolean;
}

const HEARTBEAT_MS = 60_000;

/**
 * APP-7, CTR-8: takes the edit lock at <paramref name="url"/> while the form is open, extends it every minute and
 * releases it on leave. When someone else holds it, the form is read-only until they leave or the lock is taken over.
 */
export function useEditLock(url: string, enabled: boolean) {
    const [state, setState] = React.useState<EditLockState | null>(null);
    const queryClient = useQueryClient();

    const acquire = React.useCallback(
        async (force = false) => {
            try {
                const next = await post<EditLockState>(`${url}${force ? "?force=true" : ""}`);
                setState((prev) => {
                    // Someone else saved while we waited: reload what they wrote before editing on top of it.
                    if (next.mine && prev && !prev.mine) void queryClient.invalidateQueries();
                    return next;
                });
            } catch {
                // A lock is a courtesy to colleagues: without it the save still checks the version (If-Match).
                setState(null);
            }
        },
        [url, queryClient],
    );

    React.useEffect(() => {
        if (!enabled) {
            setState(null);
            return;
        }
        void acquire();
        const timer = window.setInterval(() => void acquire(), HEARTBEAT_MS);
        const release = () => void del(url).catch(() => undefined);
        window.addEventListener("pagehide", release);
        return () => {
            window.clearInterval(timer);
            window.removeEventListener("pagehide", release);
            release();
        };
    }, [url, enabled, acquire]);

    return { lock: state, lockedByOther: state !== null && !state.mine, takeOver: () => acquire(true) };
}

/** «Сейчас редактирует …» over a form another user holds. */
export function EditLockBanner({ lock, onTakeOver }: { lock: EditLockState | null; onTakeOver: () => void }) {
    if (!lock || lock.mine) return null;
    const until = new Date(lock.expiresAt).toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit" });
    return (
        <div role="status" data-testid="edit-lock" className="flex items-center gap-3 rounded-lg border border-amber-200 bg-amber-50 px-4 py-3 text-[13px] text-amber-900">
            <Lock className="size-4 shrink-0" aria-hidden />
            <span className="grow">
                Сейчас редактирует <span className="font-medium">{lock.holderName}</span>. Форма открыта только на чтение, блокировка действует до {until}, пока коллега не закроет форму.
            </span>
            <Button variant="outline" size="sm" onClick={onTakeOver}>
                Снять блокировку
            </Button>
        </div>
    );
}
