import type { ZodType } from "zod";
import { accessToken, signIn } from "@/lib/auth";

/** RFC 7807 answer of the platform: field errors (400) or a rule of the catalog (409, 422). */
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
        readonly correlationId: string | null = null,
    ) {
        super(problem.detail ?? problem.title ?? `Ошибка ${status}`);
    }

    /** Errors keyed by field, with the keys lower-camel-cased as the forms name them («Administrator.Email» → «administrator.Email»). */
    get fieldErrors(): Record<string, string[]> {
        const result: Record<string, string[]> = {};
        for (const [key, messages] of Object.entries(this.problem.errors ?? {})) {
            const name = key
                .split(".")
                .map((part) => part.charAt(0).toLowerCase() + part.slice(1))
                .join(".");
            result[name] = messages;
        }
        return result;
    }

    /** What to show in the banner over a form: the rule, or the list of field errors. */
    get summary(): string {
        if (this.problem.detail) return this.problem.detail;
        const messages = Object.values(this.problem.errors ?? {}).flat();
        if (messages.length > 0) return messages.join(" ");
        if (this.status === 403) return "Вашей роли это действие недоступно.";
        if (this.status === 404) return "Запись не найдена.";
        return this.problem.title ?? `Ошибка сервера (${this.status}).`;
    }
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
        throw new ApiError(response.status, problem, response.headers.get("X-Correlation-Id"));
    }

    if (response.status === 202 || response.status === 204 || response.headers.get("Content-Length") === "0") {
        return undefined;
    }

    const text = await response.text();
    return text.length === 0 ? undefined : JSON.parse(text);
}

/**
 * The mutator of the generated client (orval.config.ts). orval passes the body already serialized and the Zod schema
 * of the answer, which is checked against what came back: in development and in the Playwright scenarios a mismatch throws, so a drift between the
 * platform and openapi.json shows at once; in production it is logged and the answer is used as it came.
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
    if (!schema || data === undefined) return data as T;

    const parsed = schema.safeParse(data);
    if (parsed.success) return parsed.data as T;
    const message = `${init.method ?? "GET"} ${url}: the answer does not match openapi.json`;
    if (import.meta.env.DEV || strictAnswers()) throw new Error(`${message}\n${parsed.error.message}`);
    console.error(message, parsed.error);
    return data as T;
}

/** Set by the Playwright scenarios (Browser.NewPageAsync) to make a production build as strict as development. */
const strictAnswers = () => (globalThis as { leaseCoreStrictAnswers?: boolean }).leaseCoreStrictAnswers === true;

/** The error type of the generated hooks: what {@link apiFetch} throws for an answer that is not 2xx. */
export type ErrorType<_E> = ApiError;

/** The body type of the generated mutations, as orval's mutator contract names it. */
export type BodyType<B> = B;
