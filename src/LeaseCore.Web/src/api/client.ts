import { accessToken, signIn } from "@/lib/auth";

/** RFC 7807 answer of the API: field errors (400) or a business rule (409, 422). */
export interface Problem {
    title?: string;
    detail?: string;
    status?: number;
    errors?: Record<string, string[]>;
}

export class ApiError extends Error {
    constructor(
        readonly status: number,
        readonly problem: Problem,
        /** CMN-3: the request's id in the audit journal and the logs (X-Correlation-Id). */
        readonly correlationId: string | null = null,
    ) {
        super(problem.detail ?? problem.title ?? `Ошибка ${status}`);
    }

    /** Errors keyed by field, with the keys lower-camel-cased as the forms name them. */
    get fieldErrors(): Record<string, string[]> {
        const result: Record<string, string[]> = {};
        for (const [key, messages] of Object.entries(this.problem.errors ?? {})) {
            result[key.charAt(0).toLowerCase() + key.slice(1)] = messages;
        }
        return result;
    }

    /** What to show in the banner over a form: the rule, or the list of field errors. */
    get summary(): string {
        if (this.problem.detail) return this.problem.detail;
        const messages = Object.values(this.problem.errors ?? {}).flat();
        if (messages.length > 0) return messages.join(" ");
        if (this.status === 403) return "Недостаточно прав для этого действия.";
        if (this.status === 404) return "Запись не найдена или недоступна.";
        return this.problem.title ?? `Ошибка сервера (${this.status}).`;
    }
}

export interface RequestInit {
    method?: string;
    body?: unknown;
    signal?: AbortSignal;
    headers?: Record<string, string>;
}

export async function api<T>(path: string, init?: RequestInit): Promise<T> {
    const token = await accessToken();
    const isForm = init?.body instanceof FormData;
    const response = await fetch(path, {
        method: init?.method ?? "GET",
        signal: init?.signal,
        headers: {
            Accept: "application/json",
            ...(init?.body !== undefined && !isForm ? { "Content-Type": "application/json" } : {}),
            ...(token ? { Authorization: `Bearer ${token}` } : {}),
            ...init?.headers,
        },
        body: init?.body === undefined ? undefined : isForm ? (init.body as FormData) : JSON.stringify(init.body),
    });

    if (response.status === 401) {
        await signIn();
        throw new ApiError(401, { title: "Сессия истекла" });
    }

    if (!response.ok) {
        let problem: Problem = { status: response.status };
        try {
            problem = { ...problem, ...((await response.json()) as Problem) };
        } catch {
            // Not a problem document.
        }
        throw new ApiError(response.status, problem, response.headers.get("X-Correlation-Id"));
    }

    if (response.status === 204 || response.headers.get("Content-Length") === "0") {
        return undefined as T;
    }

    return (await response.json()) as T;
}

export const get = <T>(path: string, signal?: AbortSignal) => api<T>(path, { signal });
export const post = <T>(path: string, body: unknown = {}) => api<T>(path, { method: "POST", body });
export const put = <T>(path: string, body: unknown) => api<T>(path, { method: "PUT", body });
export const del = <T>(path: string) => api<T>(path, { method: "DELETE" });

/** CMN-2: one file as multipart/form-data, a request of its own. */
export function upload<T>(path: string, file: File): Promise<T> {
    const form = new FormData();
    form.append("file", file, file.name);
    return api<T>(path, { method: "POST", body: form });
}

/** Opens a file the API serves behind the bearer token (a plain link cannot carry it). */
export async function download(path: string, name: string): Promise<void> {
    const token = await accessToken();
    const response = await fetch(path, { headers: token ? { Authorization: `Bearer ${token}` } : {} });
    if (!response.ok) throw new ApiError(response.status, { status: response.status });
    const url = URL.createObjectURL(await response.blob());
    const link = document.createElement("a");
    link.href = url;
    link.download = name;
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 10_000);
}
