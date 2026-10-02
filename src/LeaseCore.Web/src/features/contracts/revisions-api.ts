import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
    getContractGetQueryKey,
    getRevisionGetDraftQueryKey,
    revisionGetDraft,
    revisionRollbackDraft,
    revisionSaveDraft,
    revisionSignDraft,
    useRevisionDiscardDraft,
    useRevisionGetAsOf,
    useRevisionGetDraftDiff,
    useRevisionOpenDraft,
} from "@/api/generated/contracts/contracts";
import type { DraftDto, DraftInput, RevisionKind } from "@/api/generated/model";
import { apiKey } from "@/api/query";
import { isContractList } from "./api";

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

/** CTR-6: the open draft, or null when the contract has none (the API answers 204). */
export function useDraft(contractId: number) {
    return useQuery({
        queryKey: getRevisionGetDraftQueryKey(contractId),
        queryFn: async ({ signal }): Promise<DraftDto | null> => (await revisionGetDraft(contractId, { signal })) ?? null,
    });
}

/** CTR-6: two versions compared; version 0 is the revision the draft was made from. */
export function useDraftDiff(contractId: number, from: number, to: number, enabled: boolean) {
    return useRevisionGetDraftDiff(contractId, { from, to }, { query: { enabled: enabled && from !== to } });
}

/** CTR-5: the contract on a date, as known now or on another date. */
export function useContractAsOf(contractId: number, on: string | null, known: string | null) {
    return useRevisionGetAsOf(contractId, { on: on ?? undefined, known: known ?? undefined }, { query: { enabled: on !== null } });
}

export function useDraftMutations(contractId: number) {
    const client = useQueryClient();
    const draftKey = getRevisionGetDraftQueryKey(contractId);
    const keep = (draft: DraftDto) => {
        client.setQueryData(draftKey, draft);
        void client.invalidateQueries({ queryKey: apiKey`/api/contracts/${contractId}/draft/diff` });
    };
    const refreshContract = () => client.invalidateQueries({ queryKey: getContractGetQueryKey(contractId), exact: true });
    const ifMatch = (version: number) => ({ headers: { "If-Match": `"${version}"` } });

    return {
        open: useRevisionOpenDraft({
            mutation: {
                onSuccess: (draft) => {
                    keep(draft);
                    void refreshContract();
                },
            },
        }),
        save: useMutation({
            mutationFn: ({ version, input }: { version: number; input: DraftInput }) => revisionSaveDraft(contractId, input, ifMatch(version)),
            onSuccess: keep,
        }),
        rollback: useMutation({
            mutationFn: ({ version, to }: { version: number; to: number }) => revisionRollbackDraft(contractId, { version: to }, ifMatch(version)),
            onSuccess: keep,
        }),
        sign: useMutation({
            mutationFn: (version: number) => revisionSignDraft(contractId, ifMatch(version)),
            onSuccess: (contract) => {
                client.setQueryData(getContractGetQueryKey(contractId), contract);
                client.setQueryData(draftKey, null);
                void client.invalidateQueries({ predicate: isContractList });
                void client.invalidateQueries({ queryKey: apiKey`/api/contracts/${contractId}/as-of` });
            },
        }),
        discard: useRevisionDiscardDraft({
            mutation: {
                onSuccess: () => {
                    client.setQueryData(draftKey, null);
                    void refreshContract();
                },
            },
        }),
    };
}
