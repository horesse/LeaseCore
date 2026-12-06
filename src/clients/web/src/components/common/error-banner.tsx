import { Alert } from "antd";
import { TriangleAlert } from "lucide-react";
import { ApiError } from "@/api/client";

export function ErrorBanner({ error }: { error: unknown }) {
    if (!error) return null;
    const text = error instanceof ApiError ? error.summary : error instanceof Error ? error.message : String(error);
    const correlation = error instanceof ApiError && error.status >= 500 ? error.correlationId : null;
    return (
        <Alert type="error" showIcon icon={<TriangleAlert size={16} />} message={text}
            description={correlation ? <>Код обращения: <span className="mono">{correlation}</span></> : undefined} />
    );
}
