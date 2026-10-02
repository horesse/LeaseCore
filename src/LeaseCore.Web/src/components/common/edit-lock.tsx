import * as React from "react";
import { useQueryClient } from "@tanstack/react-query";
import { Lock } from "lucide-react";
import { apiFetch } from "@/api/client";
import { EditLockState } from "@/api/generated/model";
import { Button } from "@/components/ui/button";

export type { EditLockState } from "@/api/generated/model";

/** The generated functions of a lock resource: `{ take: applicationTakeLock, release: applicationReleaseLock }`. */
export interface EditLockApi {
    /** Takes or extends the lock; <c>force</c> takes it over from another user. */
    take: (id: number, params?: { force?: boolean }) => Promise<EditLockState>;
    release: (id: number) => Promise<unknown>;
}

/** The lock of a record: its generated functions and the record's id, or the lock's URL. */
export type EditLockTarget = { api: EditLockApi; id: number } | string;

/** A lock at a URL, for the callers that do not pass the generated functions yet. */
const byUrl = (url: string) => ({
    take: (force: boolean) => apiFetch<EditLockState>(`${url}${force ? "?force=true" : ""}`, { method: "POST", schema: EditLockState }),
    release: () => apiFetch<void>(url, { method: "DELETE" }),
});

const HEARTBEAT_MS = 60_000;

/**
 * APP-7, CTR-8: takes the edit lock of <paramref name="target"/> while the form is open, extends it every minute and
 * releases it on leave. When someone else holds it, the form is read-only until they leave or the lock is taken over.
 */
export function useEditLock(target: EditLockTarget, enabled: boolean) {
    const [state, setState] = React.useState<EditLockState | null>(null);
    const queryClient = useQueryClient();
    // The target is a fresh object on each render: the lock is keyed by what it is made of.
    const url = typeof target === "string" ? target : null;
    const api = typeof target === "string" ? null : target.api;
    const id = typeof target === "string" ? null : target.id;
    const lock = React.useMemo(
        () => (api && id !== null ? { take: (force: boolean) => api.take(id, force ? { force } : undefined), release: () => api.release(id) } : byUrl(url ?? "")),
        [url, api, id],
    );

    const acquire = React.useCallback(
        async (force = false) => {
            try {
                const next = await lock.take(force);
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
        [lock, queryClient],
    );

    React.useEffect(() => {
        if (!enabled) {
            setState(null);
            return;
        }
        void acquire();
        const timer = window.setInterval(() => void acquire(), HEARTBEAT_MS);
        const release = () => void lock.release().catch(() => undefined);
        window.addEventListener("pagehide", release);
        return () => {
            window.clearInterval(timer);
            window.removeEventListener("pagehide", release);
            release();
        };
    }, [lock, enabled, acquire]);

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
