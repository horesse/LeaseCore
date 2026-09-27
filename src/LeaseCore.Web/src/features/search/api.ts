import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { download, get, post } from "@/api/client";
import type { ContractStatus, Paged } from "@/api/types";
import { PAGE_SIZE } from "@/components/common/pagination";

export type FilterOperator = "Equals" | "Range" | "In" | "Contains";
export type CharacteristicKind = "String" | "Integer" | "Decimal" | "Boolean" | "Date" | "Dictionary" | "MultiDictionary" | "Money";

export const operatorLabels: Record<FilterOperator, string> = { Equals: "равно", Range: "диапазон", In: "в списке", Contains: "содержит" };

/** SRC-2: a filter on a characteristic of any item; values in invariant form (2024-05-01, 125.5, true). */
export interface CharacteristicFilter {
    code: string;
    operator: FilterOperator;
    value?: string;
    from?: string;
    to?: string;
    values?: string[];
}

export interface SearchableCharacteristic {
    code: string;
    name: string;
    type: CharacteristicKind;
    dictionaryCode: string | null;
    unit: string | null;
    operators: FilterOperator[];
}

export interface ContractHit {
    id: number;
    number: string;
    signedOn: string;
    status: ContractStatus;
    /** ORG-9: «***» without pii.read. */
    compliance: string;
    productId: number;
    productName: string;
    clientId: number;
    clientName: string;
    applicationId: number;
    applicationNumber: string;
    currency: string;
    cost: number;
    financed: number;
    termMonths: number;
    managerName: string | null;
    assetTypes: string[];
    ownerUnitId: number;
    /** SRC-1: the account's overdue amount in the contract currency; null for a partner. */
    overdue: number | null;
    overdueSince: string | null;
}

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
}

/** SRC-1, SRC-2, SRC-3: the contract register from Elasticsearch; the server adds the unit filter (ORG-6). */
function contractSearchBody(search: ContractSearch) {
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
        pageSize: PAGE_SIZE,
    };
}

/** SRC-4: the register with the current filters and order, as xlsx. */
export const exportContracts = (search: ContractSearch) => download("/api/search/contracts/export", undefined, contractSearchBody(search));

export function useContractSearch(search: ContractSearch) {
    const body = contractSearchBody(search);
    return useQuery({
        queryKey: ["contracts", "search", body],
        queryFn: () => post<Paged<ContractHit>>("/api/search/contracts", body),
        placeholderData: keepPreviousData,
    });
}

export function useSearchableCharacteristics() {
    return useQuery({ queryKey: ["search", "characteristics"], queryFn: () => get<SearchableCharacteristic[]>("/api/search/characteristics"), staleTime: 60_000 });
}

/** SRC-3: Ctrl+K over contracts. */
export function useQuickContractSearch(q: string) {
    return useQuery({
        queryKey: ["search", "quick", q],
        queryFn: () => get<ContractHit[]>(`/api/search?q=${encodeURIComponent(q)}`),
        enabled: q.length >= 2,
        placeholderData: keepPreviousData,
    });
}
