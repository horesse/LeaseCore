import {
    dictionaryArchive,
    dictionaryRestore,
    useDictionaryReopenEntry,
    useDictionaryCloseEntry,
    useDictionaryCreate,
    useDictionaryCreateEntry,
    useDictionaryDelete,
    useDictionaryEntries,
    useDictionaryUpdate,
    useDictionaryUpdateEntry,
    getDictionaryImportUrl,
} from "@/api/generated/reference-data/reference-data";
import { upload } from "@/api/client";
import { useExchangeRateImport, useExchangeRateSet } from "@/api/generated/exchange-rates/exchange-rates";
import { useCalendarDelete, useCalendarSet } from "@/api/generated/production-calendar/production-calendar";
import { useRateIndexCreate, useRateIndexSetValue } from "@/api/generated/rate-indexes/rate-indexes";
import type { EntryDto, EntryImportResult } from "@/api/generated/model";
import { apiKey, useInvalidate } from "@/api/query";
import { useMutation, useQueryClient } from "@tanstack/react-query";

/** A dictionary's entries, all of them or those in force on a date; waits for the code. */
export function useEntries(code: string | undefined, onDate?: string) {
    return useDictionaryEntries(code ?? "", onDate ? { onDate } : undefined, { query: { enabled: !!code } });
}

/** Renaming, archiving and deleting a user dictionary. */
export function useDictionaryMutations() {
    const client = useQueryClient();
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/dictionaries", "/api/reference/summary") };
    return {
        create: useDictionaryCreate({ mutation }),
        update: useDictionaryUpdate({ mutation }),
        /** Archives or restores: one action of the UI, two endpoints. */
        archive: useMutation({
            mutationFn: ({ code, archived }: { code: string; archived: boolean }) => (archived ? dictionaryArchive(code) : dictionaryRestore(code)),
            ...mutation,
        }),
        remove: useDictionaryDelete({
            mutation: {
                onSuccess: (_, { code }) => {
                    client.removeQueries({ queryKey: apiKey`/api/dictionaries/${code}` });
                    void client.invalidateQueries({ queryKey: apiKey("/api/reference/summary") });
                    return client.invalidateQueries({ queryKey: apiKey("/api/dictionaries"), exact: true });
                },
            },
        }),
    };
}

export function useEntryMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/dictionaries", "/api/reference/summary") };
    return {
        create: useDictionaryCreateEntry({ mutation }),
        update: useDictionaryUpdateEntry({ mutation }),
        close: useDictionaryCloseEntry({ mutation }),
        reopen: useDictionaryReopenEntry({ mutation }),
        /** Design R4, «Загрузить из Excel»: a file of its own, multipart. */
        importExcel: useMutation({
            mutationFn: ({ code, file }: { code: string; file: File }) => upload<EntryImportResult>(getDictionaryImportUrl(code), file),
            ...mutation,
        }),
    };
}

export function useRateMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/exchange-rates", "/api/reference/summary") };
    return { set: useExchangeRateSet({ mutation }), importNbrb: useExchangeRateImport({ mutation }) };
}

/** Is the entry in force on the date: half-open period [validFrom, validTo). */
export function isActiveOn(entry: EntryDto, date: string): boolean {
    return entry.validFrom <= date && (entry.validTo === null || date < entry.validTo);
}

/** REF-5: the days of a year that differ from the plain week. */
export function useCalendarMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/calendar") };
    return { set: useCalendarSet({ mutation }), remove: useCalendarDelete({ mutation }) };
}

/** REF-4: indexes for floating rates with the value in force today. */
export function useRateIndexMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/rate-indexes", "/api/reference/summary") };
    return { create: useRateIndexCreate({ mutation }), setValue: useRateIndexSetValue({ mutation }) };
}

/** Russian plural: 1 запись, 2 записи, 5 записей. */
export const plural = (n: number, one: string, few: string, many: string) => {
    const m10 = n % 10;
    const m100 = n % 100;
    return m10 === 1 && m100 !== 11 ? one : m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14) ? few : many;
};

/** A rate as the National Bank writes it: four decimals. */
export const rate4 = (v: number) => v.toLocaleString("ru-RU", { minimumFractionDigits: 4, maximumFractionDigits: 4 });
