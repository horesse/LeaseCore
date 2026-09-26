import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { get, post, put } from "@/api/client";
import type { Dictionary, DictionaryEntry, ExchangeRate } from "@/api/types";

export const dictionariesQuery = { queryKey: ["dictionaries"], queryFn: () => get<Dictionary[]>("/api/dictionaries") };

export function useDictionaries() {
    return useQuery(dictionariesQuery);
}

export function useEntries(code: string | undefined, onDate?: string) {
    return useQuery({
        queryKey: ["dictionaries", code, "entries", onDate ?? "all"],
        queryFn: () => get<DictionaryEntry[]>(`/api/dictionaries/${encodeURIComponent(code!)}/entries${onDate ? `?onDate=${onDate}` : ""}`),
        enabled: !!code,
    });
}

export function useCreateDictionary() {
    const client = useQueryClient();
    return useMutation({
        mutationFn: (body: { code: string; name: string; isHierarchical: boolean }) => post<Dictionary>("/api/dictionaries", body),
        onSuccess: () => client.invalidateQueries({ queryKey: ["dictionaries"] }),
    });
}

export interface CreateEntry {
    code: string;
    name: string;
    sortOrder: number;
    validFrom: string;
    validTo: string | null;
    parentId: number | null;
}

export function useEntryMutations(code: string) {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["dictionaries", code] });
    const base = `/api/dictionaries/${encodeURIComponent(code)}/entries`;
    return {
        create: useMutation({ mutationFn: (body: CreateEntry) => post<DictionaryEntry>(base, body), onSuccess: invalidate }),
        update: useMutation({
            mutationFn: ({ id, ...body }: { id: number; name: string; sortOrder: number }) => put<DictionaryEntry>(`${base}/${id}`, body),
            onSuccess: invalidate,
        }),
        close: useMutation({
            mutationFn: ({ id, validTo }: { id: number; validTo: string }) => post<DictionaryEntry>(`${base}/${id}/close`, { validTo }),
            onSuccess: invalidate,
        }),
    };
}

export function useExchangeRates(filter: { currency?: string; from?: string; to?: string }) {
    const params = new URLSearchParams();
    if (filter.currency) params.set("currency", filter.currency);
    if (filter.from) params.set("from", filter.from);
    if (filter.to) params.set("to", filter.to);
    return useQuery({
        queryKey: ["rates", filter],
        queryFn: () => get<ExchangeRate[]>(`/api/exchange-rates?${params.toString()}`),
    });
}

export function useRateMutations() {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["rates"] });
    return {
        set: useMutation({
            mutationFn: (body: { currencyCode: string; date: string; rate: number; scale: number }) => put<ExchangeRate>("/api/exchange-rates", body),
            onSuccess: invalidate,
        }),
        importNbrb: useMutation({
            mutationFn: (date: string) => post<{ date: string; imported: number }>("/api/exchange-rates/import", { date }),
            onSuccess: invalidate,
        }),
    };
}

/** Is the entry in force on the date: half-open period [validFrom, validTo). */
export function isActiveOn(entry: DictionaryEntry, date: string): boolean {
    return entry.validFrom <= date && (entry.validTo === null || date < entry.validTo);
}
