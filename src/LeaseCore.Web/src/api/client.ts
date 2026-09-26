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

export async function api<T>(path: string, init?: { method?: string; body?: unknown; signal?: AbortSignal }): Promise<T> {
    const token = await accessToken();
    const response = await fetch(path, {
        method: init?.method ?? "GET",
        signal: init?.signal,
        headers: {
            Accept: "application/json",
            ...(init?.body !== undefined ? { "Content-Type": "application/json" } : {}),
            ...(token ? { Authorization: `Bearer ${token}` } : {}),
        },
        body: init?.body !== undefined ? JSON.stringify(init.body) : undefined,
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
        throw new ApiError(response.status, problem);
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
