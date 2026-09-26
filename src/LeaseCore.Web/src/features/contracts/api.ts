import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, get, post } from "@/api/client";
import type { ConclusionPreview, Contract, ContractChange, ContractListItem, ContractStatus, Paged } from "@/api/types";
import { PAGE_SIZE } from "@/components/common/pagination";

export const contractStatusLabels: Record<ContractStatus, string> = {
    Signed: "Подписан",
    Active: "Действует",
    Completed: "Завершён",
    Terminated: "Расторгнут",
    BoughtOut: "Выкуплен",
};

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
    const params = new URLSearchParams({ page: String(filter.page ?? 1), pageSize: String(PAGE_SIZE) });
    if (filter.number) params.set("number", filter.number);
    if (filter.client) params.set("client", filter.client);
    if (filter.product) params.set("productId", String(filter.product));
    if (filter.status) params.set("status", filter.status);
    if (filter.from) params.set("signedFrom", filter.from);
    if (filter.to) params.set("signedTo", filter.to);
    if (filter.application) params.set("applicationId", String(filter.application));
    return useQuery({
        queryKey: ["contracts", "list", params.toString()],
        queryFn: () => get<Paged<ContractListItem>>(`/api/contracts?${params}`),
        placeholderData: keepPreviousData,
        enabled,
    });
}

export function useContract(id: number) {
    return useQuery({ queryKey: ["contracts", id], queryFn: () => get<Contract>(`/api/contracts/${id}`) });
}

/** E4: what the sources say today about what the revision copied; asked for only when the toggle is on. */
export function useContractChanges(id: number, enabled: boolean) {
    return useQuery({ queryKey: ["contracts", id, "changes"], queryFn: () => get<ContractChange[]>(`/api/contracts/${id}/changes`), enabled });
}

export function useConclusionPreview(applicationId: number, signedOn: string | null, enabled: boolean) {
    return useQuery({
        queryKey: ["contracts", "preview", applicationId, signedOn],
        queryFn: () => get<ConclusionPreview>(`/api/contracts/conclusion-preview?applicationId=${applicationId}${signedOn ? `&signedOn=${signedOn}` : ""}`),
        enabled: enabled && signedOn !== null,
    });
}

export function useConcludeContract() {
    const client = useQueryClient();
    return useMutation({
        mutationFn: (body: { applicationId: number; signedOn: string }) => post<Contract>("/api/contracts", body),
        onSuccess: (contract) => {
            client.setQueryData(["contracts", contract.id], contract);
            void client.invalidateQueries({ queryKey: ["contracts", "list"] });
            void client.invalidateQueries({ queryKey: ["applications"] });
        },
    });
}

export type ContractAction = "activate" | "complete" | "buyout" | "terminate";

/** CTR-7: a step with its business date; the version read goes back as If-Match. */
export function useContractAction(id: number) {
    const client = useQueryClient();
    return useMutation({
        mutationFn: ({ action, version, date, comment }: { action: ContractAction; version: number; date: string; comment?: string }) =>
            api<Contract>(`/api/contracts/${id}/${action}`, { method: "POST", body: { date, comment: comment ?? null }, headers: { "If-Match": `"${version}"` } }),
        onSuccess: (contract) => {
            client.setQueryData(["contracts", contract.id], contract);
            void client.invalidateQueries({ queryKey: ["contracts", "list"] });
        },
    });
}
