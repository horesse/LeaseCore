import { AlertCircle } from "lucide-react";
import { ApiError } from "@/api/client";

/** Server error over a form; the entered data stays (design rules «Состояния и отклик»). */
export function ErrorBanner({ error }: { error: unknown }) {
    if (!error) return null;
    const text = error instanceof ApiError ? error.summary : error instanceof Error ? error.message : String(error);
    // CMN-3: an unexpected failure names the request, so support finds it in the logs and the audit journal.
    const correlation = error instanceof ApiError && error.status >= 500 ? error.correlationId : null;
    return (
        <div role="alert" className="flex items-start gap-2 rounded-lg border border-red-200 bg-red-50 px-3.5 py-2.5 text-[13px] text-red-800">
            <AlertCircle className="mt-0.5 size-4 shrink-0" aria-hidden />
            <span>
                {text}
                {correlation && <span className="ml-1 font-mono text-xs text-red-700">Код запроса: {correlation}</span>}
            </span>
        </div>
    );
}
