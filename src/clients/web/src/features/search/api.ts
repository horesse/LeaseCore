import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { download } from "@/api/client";
import { searchSearchContracts, useSearchCharacteristics, useSearchSearch } from "@/api/generated/search/search";
import type { CharacteristicFilter, ContractSearchRequest, ContractStatus, FilterOperator } from "@/api/generated/model";
import { apiKey } from "@/api/query";
import { REGISTER_PAGE_SIZE } from "@/components/common/pagination";

/** SRC-2: a filter on a characteristic, values in invariant form (2024-05-01, 125.5, true); SRC-1: a hit of the register. */
export type { CharacteristicFilter, ContractHit } from "@/api/generated/model";

export const operatorLabels: Record<FilterOperator, string> = { Equals: "равно", Range: "диапазон", In: "в списке", Contains: "содержит" };

export type ContractSort = "signedOn" | "number" | "client" | "product" | "status" | "cost" | "financed" | "overdue";

export interface ContractSearch {
    q?: string;
    product?: number;
    status?: ContractStatus;
    from?: string;
    to?: string;
    chr?: CharacteristicFilter[];
    /** SRC-1: only contracts with an overdue amount. */
    overdue?: boolean;
    sort?: ContractSort;
    asc?: boolean;
    page?: number;
    size?: number;
}

/** SRC-1, SRC-2, SRC-3: the contract register from Elasticsearch; the server adds the unit filter (ORG-6). */
function contractSearchBody(search: ContractSearch): ContractSearchRequest {
    return {
        q: search.q ?? null,
        statuses: search.status ? [search.status] : null,
        productIds: search.product ? [search.product] : null,
        signedFrom: search.from ?? null,
        signedTo: search.to ?? null,
        characteristics: search.chr ?? null,
        overdue: search.overdue ?? null,
        sort: search.sort ?? null,
        descending: !search.asc,
        page: search.page ?? 1,
        pageSize: search.size ?? REGISTER_PAGE_SIZE,
    };
}

/** SRC-4: the register with the current filters and order, as xlsx. */
export const exportContracts = (search: ContractSearch) => download("/api/search/contracts/export", undefined, contractSearchBody(search));

export function useContractSearch(search: ContractSearch) {
    const body = contractSearchBody(search);
    return useQuery({
        queryKey: [...apiKey("/api/search/contracts"), body],
        queryFn: ({ signal }) => searchSearchContracts(body, { signal }),
        placeholderData: keepPreviousData,
    });
}

export function useSearchableCharacteristics() {
    return useSearchCharacteristics({ query: { staleTime: 60_000 } });
}

/** SRC-3: Ctrl+K over contracts. */
export function useQuickContractSearch(q: string) {
    return useSearchSearch({ q }, { query: { enabled: q.length >= 2, placeholderData: keepPreviousData } });
}
