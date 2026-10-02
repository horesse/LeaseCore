import { useQuery } from "@tanstack/react-query";
import { dealGet, getDealGetQueryKey } from "@/api/generated/deals/deals";
import type { DealOutcome, DealStage } from "@/api/generated/model";
import { orNull } from "@/api/query";

/** DEAL-1: the board's filters in the address bar. */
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

export const outcomeLabels: Record<NonNullable<DealOutcome>, string> = {
    Won: "Выиграна",
    Rejected: "Отклонено",
    Withdrawn: "Отозвано",
    Abandoned: "Брошен черновик",
    Expired: "Одобрение истекло",
    Terminated: "Договор расторгнут",
};

/** The deal of an application; null while the saga has not started it (it follows the application's events). */
export function useDeal(applicationId: number) {
    return useQuery({
        queryKey: getDealGetQueryKey(applicationId),
        queryFn: ({ signal }) => orNull(dealGet(applicationId, { signal })),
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
