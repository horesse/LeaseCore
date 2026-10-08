import { useQueryClient } from "@tanstack/react-query";
import { ApiError } from "@/api/client";

/**
 * The query key prefix of an API path: generated hooks key their queries by the path's segments
 * (`/api/dictionaries/{code}/entries` → `["api", "dictionaries", code, "entries", params]`), so a prefix covers a
 * resource and everything under it. A path with parameters is written as a tagged template, which keeps each value
 * as it is (an id stays a number, as in the generated key): apiKey`/api/contracts/${id}/documents`.
 */
export function apiKey(path: TemplateStringsArray | string, ...values: unknown[]): unknown[] {
    const segments = (text: string) => text.split("/").filter(Boolean);
    if (typeof path === "string") return segments(path);
    return path.flatMap((text, i) => (i < values.length ? [...segments(text), values[i]] : segments(text)));
}

/**
 * Refreshes the queries under API paths or keys, for a generated mutation's <c>onSuccess</c>:
 * `useDictionaryCreate({ mutation: { onSuccess: () => invalidate("/api/dictionaries") } })`.
 */
export function useInvalidate() {
    const client = useQueryClient();
    return (...keys: (string | readonly unknown[])[]) =>
        Promise.all(keys.map((key) => client.invalidateQueries({ queryKey: typeof key === "string" ? apiKey(key) : key })));
}

/** A GET whose 404 means «not there yet» rather than an error: the answer, or null. */
export async function orNull<T>(request: Promise<T>): Promise<T | null> {
    try {
        return await request;
    } catch (e) {
        if (e instanceof ApiError && e.status === 404) return null;
        throw e;
    }
}
