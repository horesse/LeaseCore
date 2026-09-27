import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, del, get, post } from "@/api/client";
import type { Contract, ContractAsOf, Draft, DraftInput, FieldChange, RevisionKind } from "@/api/types";

/** CTR-3: the kinds of supplementary agreement, what each changes and what it does to the schedule. */
export const agreementKinds: { kind: Exclude<RevisionKind, "Initial" | "RateChange">; label: string; description: string }[] = [
    { kind: "Restructuring", label: "Изменение графика", description: "Срок, тип графика, день платежа, выкуп и ставка. График пересчитывается с даты начала действия." },
    { kind: "Details", label: "Смена реквизитов", description: "Реквизиты клиента берутся из его карточки. График не меняется." },
    { kind: "ItemReplacement", label: "Замена предмета", description: "Характеристики предметов при той же стоимости. График не меняется." },
    { kind: "Participants", label: "Изменение участников", description: "Поручители, солизингополучатели, агенты. График не меняется." },
    { kind: "EarlyBuyout", label: "Досрочный выкуп", description: "Остаток стоимости к оплате одной строкой на дату начала действия." },
    { kind: "Termination", label: "Расторжение", description: "После даты начала действия платежей нет, договор расторгается." },
];

export const revisionKindLabels: Record<RevisionKind, string> = {
    Initial: "Договор",
    RateChange: "Изменение ставки по индексу",
    ...Object.fromEntries(agreementKinds.map((k) => [k.kind, k.label])),
} as Record<RevisionKind, string>;

const draftKey = (contractId: number) => ["contracts", contractId, "draft"] as const;

/** CTR-6: the open draft, or null when the contract has none. */
export function useDraft(contractId: number) {
    return useQuery({
        queryKey: draftKey(contractId),
        queryFn: async () => (await get<Draft | undefined>(`/api/contracts/${contractId}/draft`)) ?? null,
    });
}

/** CTR-6: two versions compared; version 0 is the revision the draft was made from. */
export function useDraftDiff(contractId: number, from: number, to: number, enabled: boolean) {
    return useQuery({
        queryKey: [...draftKey(contractId), "diff", from, to],
        queryFn: () => get<FieldChange[]>(`/api/contracts/${contractId}/draft/diff?from=${from}&to=${to}`),
        enabled: enabled && from !== to,
    });
}

/** CTR-5: the contract on a date, as known now or on another date. */
export function useContractAsOf(contractId: number, on: string | null, known: string | null) {
    return useQuery({
        queryKey: ["contracts", contractId, "as-of", on, known],
        queryFn: () => get<ContractAsOf>(`/api/contracts/${contractId}/as-of?on=${on}${known ? `&known=${known}` : ""}`),
        enabled: on !== null,
    });
}

export function useDraftMutations(contractId: number) {
    const client = useQueryClient();
    const keep = (draft: Draft) => {
        client.setQueryData(draftKey(contractId), draft);
        void client.invalidateQueries({ queryKey: [...draftKey(contractId), "diff"] });
    };
    const refreshContract = () => client.invalidateQueries({ queryKey: ["contracts", contractId], exact: true });
    const ifMatch = (version: number) => ({ "If-Match": `"${version}"` });

    return {
        open: useMutation({
            mutationFn: (kind: RevisionKind) => post<Draft>(`/api/contracts/${contractId}/draft`, { kind }),
            onSuccess: (draft) => {
                keep(draft);
                void refreshContract();
            },
        }),
        save: useMutation({
            mutationFn: ({ version, input }: { version: number; input: DraftInput }) =>
                api<Draft>(`/api/contracts/${contractId}/draft`, { method: "PUT", body: input, headers: ifMatch(version) }),
            onSuccess: keep,
        }),
        rollback: useMutation({
            mutationFn: ({ version, to }: { version: number; to: number }) =>
                api<Draft>(`/api/contracts/${contractId}/draft/rollback`, { method: "POST", body: { version: to }, headers: ifMatch(version) }),
            onSuccess: keep,
        }),
        sign: useMutation({
            mutationFn: (version: number) => api<Contract>(`/api/contracts/${contractId}/draft/sign`, { method: "POST", body: {}, headers: ifMatch(version) }),
            onSuccess: (contract) => {
                client.setQueryData(["contracts", contractId], contract);
                client.setQueryData(draftKey(contractId), null);
                void client.invalidateQueries({ queryKey: ["contracts", "list"] });
                void client.invalidateQueries({ queryKey: ["contracts", contractId, "as-of"] });
            },
        }),
        discard: useMutation({
            mutationFn: () => del<void>(`/api/contracts/${contractId}/draft`),
            onSuccess: () => {
                client.setQueryData(draftKey(contractId), null);
                void refreshContract();
            },
        }),
    };
}
