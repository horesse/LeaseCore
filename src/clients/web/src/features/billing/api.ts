import { keepPreviousData, useMutation, useQuery } from "@tanstack/react-query";
import { download, upload } from "@/api/client";
import { orNull, useInvalidate } from "@/api/query";
import { billingGetContract, getBillingGetContractQueryKey, useBillingAccounts, useBillingRefund, useReconciliationGet } from "@/api/generated/billing/billing";
import { getBillingExportUrl, getBillingImportUrl, useBillingBind, useBillingCreate, useBillingList, useBillingReverse, useBillingSplit } from "@/api/generated/payments/payments";
import type { BillingExportParams, ChargeKind, ChargeState, PaymentMatch, PaymentState, StatementImport } from "@/api/generated/model";
import { REGISTER_PAGE_SIZE } from "@/components/common/pagination";

export type { AccountView, PaymentState } from "@/api/generated/model";

export type PaymentSort = "date" | "amount" | "payer" | "contract";

export const paymentStateLabels: Record<PaymentState, string> = {
    Unmatched: "Ожидает",
    AwaitingRate: "Нет курса",
    Allocated: "Разнесён",
    Partial: "Частично",
    Advance: "С авансом",
    Reversed: "Сторнирован",
    Split: "Разделён",
};

export const matchLabels: Record<NonNullable<PaymentMatch>, string> = {
    ContractNumber: "по номеру в назначении",
    PayerUnp: "по УНП плательщика",
    Manual: "вручную",
};

export const chargeStateLabels: Record<ChargeState, string> = { Paid: "Оплачено", Future: "Будущее", Due: "К оплате", Overdue: "Просрочено" };

export interface PaymentsSearch {
    queue?: boolean;
    state?: PaymentState;
    from?: string;
    to?: string;
    currency?: string;
    q?: string;
    sort?: PaymentSort;
    asc?: boolean;
    page?: number;
    size?: number;
}

/** «Платёж № 3», «Аванс», «Пеня за 16.10.2026». */
export function describeCharge(kind: ChargeKind, number: number, due: string, formatDate: (iso: string) => string): string {
    switch (kind) {
        case "Advance":
            return "Аванс";
        case "Buyout":
            return "Выкупная стоимость";
        case "Commission":
            return "Комиссия";
        case "Penalty":
            return `Пеня за ${formatDate(due)}`;
        default:
            return `Платёж № ${number}`;
    }
}

/** PAY-2, SRC-1: the filters and order of the payments register and the queue. */
function paymentFilter(search: PaymentsSearch): BillingExportParams {
    return {
        unmatched: search.queue || undefined,
        state: search.state || undefined,
        from: search.from || undefined,
        to: search.to || undefined,
        currency: search.currency || undefined,
        q: search.q || undefined,
        sort: search.sort || undefined,
        desc: search.asc ? false : undefined,
    };
}

/** SRC-4: the register with the current filters and order, as xlsx. */
export const exportPayments = (search: PaymentsSearch) => download(getBillingExportUrl(paymentFilter(search)));

export function usePayments(search: PaymentsSearch) {
    return useBillingList({ ...paymentFilter(search), page: search.page ?? 1, pageSize: search.size ?? REGISTER_PAGE_SIZE }, { query: { placeholderData: keepPreviousData } });
}

/**
 * PAY-8: the contract's account on a date; null when the account is not opened yet (or not visible). PAY-6: with
 * <paramref>known</paramref>, as the ledger stood at the end of that day.
 */
export function useAccount(contractId: number, on: string | null, known: string | null = null, enabled = true) {
    const params = { on: on ?? undefined, known: known ?? undefined };
    return useQuery({
        queryKey: getBillingGetContractQueryKey(contractId, params),
        queryFn: ({ signal }) => orNull(billingGetContract(contractId, params, { signal })),
        enabled,
        placeholderData: keepPreviousData,
    });
}

export function useAccountLookup(q: string, enabled: boolean) {
    return useBillingAccounts({ q }, { query: { enabled, placeholderData: keepPreviousData } });
}

export function usePaymentMutations() {
    const invalidate = useInvalidate();
    // A payment moves the register, the account and the debt in the contracts register.
    const mutation = { onSuccess: () => invalidate("/api/payments", "/api/billing", "/api/search/contracts") };
    return {
        importStatement: useMutation({ mutationFn: (file: File) => upload<StatementImport>(getBillingImportUrl(), file), ...mutation }),
        enter: useBillingCreate({ mutation }),
        bind: useBillingBind({ mutation }),
        split: useBillingSplit({ mutation }),
        refund: useBillingRefund({ mutation }),
        reverse: useBillingReverse({ mutation }),
    };
}

/** PAY-11: the reconciliation act of a contract for a period; balances are what the client owes (negative: an overpayment). */
export function useReconciliation(contractId: number, from: string | null, to: string | null) {
    return useReconciliationGet(
        contractId,
        { from: from ?? undefined, to: to ?? undefined },
        { query: { enabled: !!from && !!to && from <= to, placeholderData: keepPreviousData } },
    );
}
