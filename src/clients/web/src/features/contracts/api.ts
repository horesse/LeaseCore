import { keepPreviousData, useMutation, useQueryClient, type Query } from "@tanstack/react-query";
import {
    contractActivate,
    contractBuyOut,
    contractComplete,
    contractTerminate,
    getContractGetQueryKey,
    useContractConclude,
    useContractGetChanges,
    useContractList,
    useContractPreviewConclusion,
} from "@/api/generated/contracts/contracts";
import type { ContractDto, ContractStatus } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { PAGE_SIZE } from "@/components/common/pagination";
import { EMPTY, formatDate, formatNumber } from "@/lib/format";

export const contractStatusLabels: Record<ContractStatus, string> = {
    Signed: "Подписан",
    Active: "Действует",
    Completed: "Завершён",
    Terminated: "Расторгнут",
    BoughtOut: "Выкуплен",
};

export function formatCharacteristic(value: unknown, type: string, isIdentifier = false): string {
    if (value == null) return EMPTY;
    if (typeof value === "boolean") return value ? "Да" : "Нет";
    if (typeof value === "number") return isIdentifier ? String(value) : formatNumber(value);
    if (type === "Date" && typeof value === "string") return formatDate(value);
    if (Array.isArray(value)) return value.join(", ");
    return String(value);
}

/**
 * The label of a value the API sends as a plain string (a status in the search index, a role or a strategy in a
 * snapshot) or masked as «***» (ORG-9): the label when there is one, the value as it came otherwise.
 */
export function labelOf(labels: Record<string, string>, value: string): string {
    return labels[value] ?? value;
}

export interface ContractsFilter {
    number?: string;
    client?: string;
    product?: number;
    status?: ContractStatus;
    from?: string;
    to?: string;
    page?: number;
}

export function useContracts(filter: ContractsFilter & { application?: number }, enabled = true) {
    return useContractList(
        {
            page: filter.page ?? 1,
            pageSize: PAGE_SIZE,
            number: filter.number || undefined,
            client: filter.client || undefined,
            productId: filter.product || undefined,
            status: filter.status || undefined,
            signedFrom: filter.from || undefined,
            signedTo: filter.to || undefined,
            applicationId: filter.application || undefined,
        },
        { query: { placeholderData: keepPreviousData, enabled } },
    );
}

/** The register's pages: `["api", "contracts", params]`, not a contract under them. */
export const isContractList = (query: Query) => query.queryKey[0] === "api" && query.queryKey[1] === "contracts" && (query.queryKey.length === 2 || typeof query.queryKey[2] === "object");

/** E4: what the sources say today about what the revision copied; asked for only when the toggle is on. */
export function useContractChanges(id: number, enabled: boolean) {
    return useContractGetChanges(id, { query: { enabled } });
}

export function useConclusionPreview(applicationId: number, signedOn: string | null, enabled: boolean) {
    return useContractPreviewConclusion({ applicationId, signedOn: signedOn ?? undefined }, { query: { enabled: enabled && signedOn !== null } });
}

export function useConcludeContract() {
    const client = useQueryClient();
    const invalidate = useInvalidate();
    return useContractConclude({
        mutation: {
            onSuccess: (contract) => {
                client.setQueryData(getContractGetQueryKey(contract.id), contract);
                void client.invalidateQueries({ predicate: isContractList });
                void invalidate("/api/applications");
            },
        },
    });
}

export type ContractAction = "activate" | "complete" | "buyout" | "terminate";

const actions = { activate: contractActivate, complete: contractComplete, buyout: contractBuyOut, terminate: contractTerminate };

/** CTR-7: a step with its business date; the version read goes back as If-Match. */
export function useContractAction(id: number) {
    const client = useQueryClient();
    return useMutation({
        mutationFn: ({ action, version, date, comment }: { action: ContractAction; version: number; date: string; comment?: string }): Promise<ContractDto> =>
            actions[action](id, { date, comment: comment ?? null }, { headers: { "If-Match": `"${version}"` } }),
        onSuccess: (contract) => {
            client.setQueryData(getContractGetQueryKey(contract.id), contract);
            void client.invalidateQueries({ predicate: isContractList });
        },
    });
}
