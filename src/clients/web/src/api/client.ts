import type { ZodType } from "zod";
import { accessToken, signIn } from "@/lib/auth";

/** RFC 7807 answer of the API: field errors (400) or a business rule (409, 422). */
export interface Problem {
    title?: string;
    detail?: string;
    status?: number;
    errors?: Record<string, string[]>;
    /** The API's code of a refusal about the company itself: TENANT_READ_ONLY, TENANT_DISABLED, FEATURE_NOT_IN_PLAN… */
    code?: string;
}

/**
 * What the API said about the company in the middle of the work (docs/multitenancy.md): «tenant-changed» when its
 * status no longer lets the user in (closed, being prepared), so the screen of the status replaces the app;
 * «read-only» when a write met 423, so the app explains why nothing was saved; «quota-exceeded» when the company
 * reached a limit of its plan (422 QUOTA_EXCEEDED), with the problem as the event's detail; «maintenance» when the
 * platform moves the company's database (423 TENANT_MAINTENANCE) and writes wait for a few minutes.
 */
export const tenantEvents = new EventTarget();

const tenantCodes: Record<string, string> = {
    TENANT_DISABLED: "tenant-changed",
    TENANT_PROVISIONING: "tenant-changed",
    TENANT_NOT_FOUND: "tenant-changed",
    TENANT_READ_ONLY: "read-only",
    TENANT_MAINTENANCE: "maintenance",
    QUOTA_EXCEEDED: "quota-exceeded",
};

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
        if (this.status === 423) return "Работа компании приостановлена, доступен только просмотр.";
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

    return (await read(response)) as T;
}

/** The answer's JSON, or {@link ApiError} for a status that is not 2xx; a 401 sends the user to sign in again. */
async function read(response: Response): Promise<unknown> {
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
        const event = problem.code ? tenantCodes[problem.code] : undefined;
        if (event) tenantEvents.dispatchEvent(new CustomEvent<Problem>(event, { detail: problem }));
        throw new ApiError(response.status, problem, response.headers.get("X-Correlation-Id"));
    }

    if (response.status === 204 || response.headers.get("Content-Length") === "0") {
        return undefined;
    }

    return await response.json();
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

/**
 * Opens a file the API serves behind the bearer token (a plain link cannot carry it). Without <c>name</c> the file is
 * named as the server names it; with <c>body</c> the request is a POST of that JSON (SRC-4: the register's filters).
 */
export async function download(path: string, name?: string, body?: unknown): Promise<void> {
    const token = await accessToken();
    const headers: Record<string, string> = token ? { Authorization: `Bearer ${token}` } : {};
    if (body !== undefined) headers["Content-Type"] = "application/json";
    const response = await fetch(path, body === undefined ? { headers } : { method: "POST", headers, body: JSON.stringify(body) });
    if (!response.ok) throw new ApiError(response.status, await response.json().catch(() => ({ status: response.status })));
    const url = URL.createObjectURL(await response.blob());
    const link = document.createElement("a");
    link.href = url;
    link.download = name ?? fileName(response.headers.get("Content-Disposition")) ?? "download";
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 10_000);
}

/** The name from <c>Content-Disposition</c>, the UTF-8 form first: «Договоры 27.09.2026.xlsx». */
function fileName(disposition: string | null): string | null {
    if (!disposition) return null;
    const encoded = /filename\*=UTF-8''([^;]+)/i.exec(disposition);
    if (encoded) return decodeURIComponent(encoded[1]);
    return /filename="?([^";]+)"?/i.exec(disposition)?.[1] ?? null;
}

/**
 * The mutator of the generated client (orval.config.ts): every call of src/api/generated goes through here. orval
 * passes the body already serialized and the Zod schema of the answer, which is checked against what came back. In
 * development and in the Playwright scenarios a mismatch throws, so a drift between the API and openapi.json shows at
 * once; in production it is logged and the answer is used as it came.
 */
export async function apiFetch<T>(url: string, options: globalThis.RequestInit & { schema?: ZodType }): Promise<T> {
    const { schema, ...init } = options;
    const token = await accessToken();
    const response = await fetch(url, {
        ...init,
        headers: {
            Accept: "application/json",
            ...(token ? { Authorization: `Bearer ${token}` } : {}),
            ...(init.headers as Record<string, string> | undefined),
        },
    });
    const data = await read(response);
    if (!schema) return data as T;

    const parsed = schema.safeParse(data);
    if (parsed.success) return parsed.data as T;
    const message = `${init.method ?? "GET"} ${url}: the answer does not match openapi.json`;
    if (import.meta.env.DEV || strictAnswers()) throw new Error(`${message}\n${parsed.error.message}`);
    console.error(message, parsed.error);
    return data as T;
}

/** Set by the Playwright scenarios (Browser.SignInAsync) to make a production build as strict as development. */
const strictAnswers = () => (globalThis as { leaseCoreStrictAnswers?: boolean }).leaseCoreStrictAnswers === true;

/** The error type of the generated hooks: what {@link apiFetch} throws for an answer that is not 2xx. */
export type ErrorType<_E> = ApiError;

/** The body type of the generated mutations, as orval's mutator contract names it. */
export type BodyType<B> = B;
