import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { ApiError, get } from "@/api/client";
import type { ComplianceStatus } from "@/api/types";

export type DealStage = "Draft" | "Review" | "Approved" | "Contracted" | "Won" | "Lost";
export type DealOutcome = "Won" | "Rejected" | "Withdrawn" | "Abandoned" | "Expired" | "Terminated";

/** DEAL-1: a deal on the board, from the saga that follows the application to its first payment. */
export interface DealCard {
    id: number;
    number: string;
    date: string;
    stage: DealStage;
    productId: number;
    productName: string;
    clientId: number | null;
    clientName: string | null;
    amount: number | null;
    currency: string | null;
    /** Masked to null without pii.read (ORG-9). */
    compliance: ComplianceStatus | null;
    managerName: string | null;
    startedAt: string;
    stageSince: string;
    /** When the managers are reminded about the stage. */
    remindAt: string | null;
    /** When the stage times out: the application is closed, or the missing first payment is reported. */
    dueAt: string | null;
    /** The reminder of the stage went out. */
    stalled: boolean;
    contractId: number | null;
    contractNumber: string | null;
    firstPaymentDue: string | null;
    firstPaymentAmount: number | null;
    outcome: DealOutcome | null;
    closeReason: string | null;
    closedAt: string | null;
}

export interface DealStep {
    stage: DealStage;
    title: string;
    comment: string | null;
    byName: string | null;
    /** Done by the deal's clock, not by a person. */
    automatic: boolean;
    at: string;
}

export interface DealBoard {
    columns: { stage: DealStage; count: number; stalled: number }[];
    items: DealCard[];
}

export interface DealsFilter {
    q?: string;
    product?: number;
    stalled?: boolean;
}

export const stageLabels: Record<DealStage, string> = {
    Draft: "Черновик",
    Review: "Рассмотрение",
    Approved: "Одобрено",
    Contracted: "Договор",
    Won: "Первый платёж",
    Lost: "Закрыто",
};

/** What each column waits for: the next step of the way. */
export const stageHints: Record<DealStage, string> = {
    Draft: "менеджер заполняет и отправляет",
    Review: "ждёт решения",
    Approved: "можно заключать договор",
    Contracted: "ждём первый платёж",
    Won: "за 30 дней",
    Lost: "за 30 дней",
};

export const outcomeLabels: Record<DealOutcome, string> = {
    Won: "Выиграна",
    Rejected: "Отклонено",
    Withdrawn: "Отозвано",
    Abandoned: "Брошен черновик",
    Expired: "Одобрение истекло",
    Terminated: "Договор расторгнут",
};

export function useDealBoard(filter: DealsFilter) {
    const params = new URLSearchParams();
    if (filter.q) params.set("q", filter.q);
    if (filter.product) params.set("productId", String(filter.product));
    if (filter.stalled) params.set("stalled", "true");
    return useQuery({
        queryKey: ["deals", "board", params.toString()],
        queryFn: () => get<DealBoard>(`/api/deals?${params}`),
        placeholderData: keepPreviousData,
        refetchInterval: 60_000,
    });
}

/** The deal of an application; null while the saga has not started it (it follows the application's events). */
export function useDeal(applicationId: number) {
    return useQuery({
        queryKey: ["deals", applicationId],
        queryFn: async () => {
            try {
                return await get<{ deal: DealCard; steps: DealStep[] }>(`/api/deals/${applicationId}`);
            } catch (e) {
                if (e instanceof ApiError && e.status === 404) return null;
                throw e;
            }
        },
        refetchInterval: 30_000,
    });
}

const span = (minutes: number) => (minutes >= 1440 ? `${Math.floor(minutes / 1440)} дн.` : minutes >= 60 ? `${Math.floor(minutes / 60)} ч` : `${Math.max(minutes, 1)} мин`);

/** «через 3 дн.», «2 ч назад»: how far a moment is from now, in the largest whole unit. */
export function relative(iso: string, now = Date.now()): string {
    const minutes = Math.round((new Date(iso).getTime() - now) / 60_000);
    return minutes >= 0 ? `через ${span(minutes)}` : `${span(-minutes)} назад`;
}

/** «3 дн.»: how long since a moment; a server clock slightly ahead of the browser counts as just now. */
export function elapsed(iso: string, now = Date.now()): string {
    return span(Math.max(0, Math.round((now - new Date(iso).getTime()) / 60_000)));
}
