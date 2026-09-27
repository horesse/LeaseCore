import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { del, get, post, put } from "@/api/client";
import type { Dictionary, DictionaryEntry, DictionaryUsage, ExchangeRate } from "@/api/types";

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

export function useDictionaryUsage(code: string | undefined, enabled = true) {
    return useQuery({
        queryKey: ["dictionaries", code, "usage"],
        queryFn: () => get<DictionaryUsage>(`/api/dictionaries/${encodeURIComponent(code!)}/usage`),
        enabled: !!code && enabled,
    });
}

/** Renaming, archiving and deleting a user dictionary (вне ТЗ). */
export function useDictionaryMutations(code: string) {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["dictionaries"] });
    const base = `/api/dictionaries/${encodeURIComponent(code)}`;
    return {
        update: useMutation({
            mutationFn: (body: { name: string; description: string | null }) => put<Dictionary>(base, body),
            onSuccess: invalidate,
        }),
        archive: useMutation({
            mutationFn: (archived: boolean) => post<Dictionary>(`${base}/${archived ? "archive" : "restore"}`, {}),
            onSuccess: invalidate,
        }),
        remove: useMutation({
            mutationFn: () => del<void>(base),
            onSuccess: () => {
                client.removeQueries({ queryKey: ["dictionaries", code] });
                return client.invalidateQueries({ queryKey: ["dictionaries"], exact: true });
            },
        }),
    };
}

export interface CreateEntry {
    code: string;
    name: string;
    sortOrder: number;
    validFrom: string;
    validTo: string | null;
    parentId: number | null;
    value: number | null;
}

export function useEntryMutations(code: string) {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["dictionaries", code] });
    const base = `/api/dictionaries/${encodeURIComponent(code)}/entries`;
    return {
        create: useMutation({ mutationFn: (body: CreateEntry) => post<DictionaryEntry>(base, body), onSuccess: invalidate }),
        update: useMutation({
            mutationFn: ({ id, ...body }: { id: number; name: string; sortOrder: number; value: number | null }) => put<DictionaryEntry>(`${base}/${id}`, body),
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
            mutationFn: (date: string) => post<{ date: string; added: number; updated: number; unchanged: number }>("/api/exchange-rates/import", { date }),
            onSuccess: invalidate,
        }),
    };
}

/** Is the entry in force on the date: half-open period [validFrom, validTo). */
export function isActiveOn(entry: DictionaryEntry, date: string): boolean {
    return entry.validFrom <= date && (entry.validTo === null || date < entry.validTo);
}

export type CalendarDayKind = "Holiday" | "WorkingDay";

export interface CalendarDay {
    date: string;
    kind: CalendarDayKind;
    name: string;
}

/** REF-5: the days of a year that differ from the plain week. */
export function useCalendar(year: number) {
    return useQuery({ queryKey: ["calendar", year], queryFn: () => get<CalendarDay[]>(`/api/calendar?year=${year}`) });
}

export function useCalendarMutations() {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["calendar"] });
    return {
        set: useMutation({
            mutationFn: ({ date, ...body }: CalendarDay) => put<CalendarDay>(`/api/calendar/${date}`, body),
            onSuccess: invalidate,
        }),
        remove: useMutation({ mutationFn: (date: string) => del<void>(`/api/calendar/${date}`), onSuccess: invalidate }),
    };
}

export interface RateIndex {
    id: number;
    code: string;
    name: string;
    current: number | null;
    currentFrom: string | null;
}

export interface RateIndexValue {
    date: string;
    value: number;
}

/** REF-4: indexes for floating rates with the value in force today. */
export function useRateIndexes() {
    return useQuery({ queryKey: ["rate-indexes"], queryFn: () => get<RateIndex[]>("/api/rate-indexes") });
}

export function useRateIndexValues(code: string | undefined) {
    return useQuery({
        queryKey: ["rate-indexes", code, "values"],
        queryFn: () => get<RateIndexValue[]>(`/api/rate-indexes/${encodeURIComponent(code!)}/values`),
        enabled: !!code,
    });
}

export function useRateIndexMutations() {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["rate-indexes"] });
    return {
        create: useMutation({ mutationFn: (body: { code: string; name: string }) => post<RateIndex>("/api/rate-indexes", body), onSuccess: invalidate }),
        setValue: useMutation({
            mutationFn: ({ code, ...body }: { code: string; date: string; value: number }) => put<RateIndexValue>(`/api/rate-indexes/${encodeURIComponent(code)}/values`, body),
            onSuccess: invalidate,
        }),
    };
}
