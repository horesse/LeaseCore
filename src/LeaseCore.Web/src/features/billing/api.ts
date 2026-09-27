import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ApiError, download, get, post, upload } from "@/api/client";
import { PAGE_SIZE } from "@/components/common/pagination";

export type PaymentState = "Unmatched" | "AwaitingRate" | "Allocated" | "Partial" | "Advance" | "Reversed" | "Split";
export type PaymentMatch = "ContractNumber" | "PayerUnp" | "Manual";
export type ChargeKind = "Advance" | "Lease" | "Buyout" | "Commission" | "Penalty";
export type ChargeState = "Paid" | "Future" | "Due" | "Overdue";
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

export const matchLabels: Record<PaymentMatch, string> = {
    ContractNumber: "по номеру в назначении",
    PayerUnp: "по УНП плательщика",
    Manual: "вручную",
};

export const chargeStateLabels: Record<ChargeState, string> = { Paid: "Оплачено", Future: "Будущее", Due: "К оплате", Overdue: "Просрочено" };

export interface PaymentRow {
    id: number;
    valueDate: string;
    payerName: string;
    payerUnp: string | null;
    purpose: string;
    amount: number;
    currency: string;
    contractId: number | null;
    contractNumber: string | null;
    matchedBy: PaymentMatch | null;
    state: PaymentState;
    contractAmount: number | null;
    contractCurrency: string | null;
    allocated: number;
    source: "Manual" | "Statement";
    statementFile: string | null;
    createdAt: string;
    createdByName: string | null;
}

export interface PaymentPage {
    items: PaymentRow[];
    total: number;
    page: number;
    pageSize: number;
    unmatched: number;
}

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
}

export interface StatementImport {
    fileName: string;
    imported: number;
    duplicates: number;
    matched: number;
    unmatched: number;
}

export interface BalanceView {
    date: string;
    charged: number;
    paid: number;
    overdue: number;
    overdueSince: string | null;
    advance: number;
    debt: number;
    rate: number | null;
    rateDate: string | null;
    chargedByn: number | null;
    paidByn: number;
    overdueByn: number | null;
    advanceByn: number | null;
    debtByn: number | null;
}

export interface ChargeView {
    id: number;
    kind: ChargeKind;
    number: number;
    dueDate: string;
    amount: number;
    principal: number | null;
    income: number | null;
    vat: number | null;
    penaltyBase: number | null;
    penaltyRate: number | null;
    paid: number;
    outstanding: number;
    state: ChargeState;
}

export interface AllocationView {
    id: number;
    date: string;
    chargeId: number;
    chargeKind: ChargeKind;
    chargeNumber: number;
    chargeDue: string;
    amount: number;
    paymentAmount: number;
    fromAdvance: boolean;
}

export interface PaymentView {
    id: number;
    valueDate: string;
    amount: number;
    currency: string;
    payerName: string;
    purpose: string;
    matchedBy: PaymentMatch | null;
    state: PaymentState;
    contractAmount: number | null;
    paymentRate: number | null;
    contractRate: number | null;
    rate: number | null;
    rateDate: string | null;
    bynAmount: number | null;
    allocated: number;
    advance: number;
    reversedAt: string | null;
    reversedByName: string | null;
    reversalReason: string | null;
    allocations: AllocationView[];
    reversals: number;
    /** PAY-10: returned to the client, in the contract currency. */
    refunded: number;
    source: "Manual" | "Statement" | "Split";
}

export interface AccountView {
    contractId: number;
    contractNumber: string;
    currency: string;
    strategy: "PenaltiesOverdueCurrent" | "ByPurpose";
    exchangeRateMarkupPercent: number;
    penaltyRatePerDay: number;
    openedOn: string;
    reconciledThrough: string | null;
    /** PAY-6, E6: the account as the ledger stood at the end of this day; null for now. */
    knownOn: string | null;
    balance: BalanceView;
    charges: ChargeView[];
    payments: PaymentView[];
    annulled: AnnulledChargeView[];
    replays: ReplayView[];
    /** PAY-9: FX differences in BYN, one line per allocation paid after its charge fell due. */
    fxDifferences: FxDifference[];
    /** PAY-10: overpayments returned to the client. */
    refunds: RefundView[];
}

export interface RefundView {
    id: number;
    date: string;
    amount: number;
    bynAmount: number;
    reason: string;
    createdAt: string;
    createdByName: string | null;
}

export interface FxDifference {
    allocationId: number;
    paymentId: number;
    chargeId: number;
    kind: ChargeKind;
    number: number;
    dueDate: string;
    paidOn: string;
    amount: number;
    dueRate: number;
    paidRate: number;
    dueByn: number;
    paidByn: number;
    difference: number;
}

/** PAY-6: a scheduled charge a later revision replaced. */
export interface AnnulledChargeView {
    id: number;
    kind: ChargeKind;
    number: number;
    dueDate: string;
    amount: number;
    annulledAt: string;
    revisionNumber: number | null;
}

export type ReplayCause = "Revision" | "Payment" | "PaymentReversal" | "Job";

/** PAY-6: one re-allocation of the account, newest first. */
export interface ReplayView {
    id: number;
    cause: ReplayCause;
    revisionNumber: number | null;
    paymentId: number | null;
    from: string;
    through: string;
    chargesAnnulled: number;
    chargesAdded: number;
    allocationsReversed: number;
    amountReversed: number;
    allocationsMade: number;
    amountAllocated: number;
    penaltiesAnnulled: number;
    penaltiesAccrued: number;
    overdueBefore: number;
    overdueAfter: number;
    advanceBefore: number;
    advanceAfter: number;
    createdAt: string;
}

export interface AccountRef {
    contractId: number;
    contractNumber: string;
    clientName: string;
    clientUnp: string | null;
    currency: string;
}

export interface ManualPayment {
    contractId: number | null;
    valueDate: string;
    amount: number;
    currency: string;
    payerName: string;
    payerUnp: string | null;
    purpose: string | null;
    targetChargeId: number | null;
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

/** PAY-2, SRC-1: the payments register and the queue. */
function paymentParams(search: PaymentsSearch) {
    const params = new URLSearchParams({ page: String(search.page ?? 1), pageSize: String(PAGE_SIZE) });
    if (search.queue) params.set("unmatched", "true");
    if (search.state) params.set("state", search.state);
    if (search.from) params.set("from", search.from);
    if (search.to) params.set("to", search.to);
    if (search.currency) params.set("currency", search.currency);
    if (search.q) params.set("q", search.q);
    if (search.sort) params.set("sort", search.sort);
    if (search.asc) params.set("desc", "false");
    return params;
}

/** SRC-4: the register with the current filters and order, as xlsx. */
export const exportPayments = (search: PaymentsSearch) => download(`/api/payments/export?${paymentParams(search)}`);

export function usePayments(search: PaymentsSearch) {
    const params = paymentParams(search);
    return useQuery({
        queryKey: ["payments", "list", params.toString()],
        queryFn: () => get<PaymentPage>(`/api/payments?${params}`),
        placeholderData: keepPreviousData,
    });
}

/**
 * PAY-8: the contract's account on a date; null when the account is not opened yet (or not visible). PAY-6: with
 * <paramref>known</paramref>, as the ledger stood at the end of that day.
 */
export function useAccount(contractId: number, on: string | null, known: string | null = null, enabled = true) {
    const params = new URLSearchParams();
    if (on) params.set("on", on);
    if (known) params.set("known", known);
    const query = params.size > 0 ? `?${params}` : "";
    return useQuery({
        queryKey: ["billing", contractId, on, known],
        enabled,
        queryFn: async () => {
            try {
                return await get<AccountView>(`/api/billing/contracts/${contractId}${query}`);
            } catch (error) {
                if (error instanceof ApiError && error.status === 404) return null;
                throw error;
            }
        },
        placeholderData: keepPreviousData,
    });
}

export function useAccountLookup(q: string, enabled: boolean) {
    return useQuery({
        queryKey: ["billing", "accounts", q],
        queryFn: () => get<AccountRef[]>(`/api/billing/accounts?q=${encodeURIComponent(q)}`),
        enabled,
        placeholderData: keepPreviousData,
    });
}

function useInvalidate() {
    const client = useQueryClient();
    return () => {
        void client.invalidateQueries({ queryKey: ["payments"] });
        void client.invalidateQueries({ queryKey: ["billing"] });
        void client.invalidateQueries({ queryKey: ["contracts", "search"] });
    };
}

export function usePaymentMutations() {
    const invalidate = useInvalidate();
    return {
        importStatement: useMutation({ mutationFn: (file: File) => upload<StatementImport>("/api/payments/import", file), onSuccess: invalidate }),
        enter: useMutation({ mutationFn: (body: ManualPayment) => post<PaymentRow>("/api/payments", body), onSuccess: invalidate }),
        bind: useMutation({
            mutationFn: ({ id, contractId, targetChargeId }: { id: number; contractId: number; targetChargeId?: number | null }) =>
                post<PaymentRow>(`/api/payments/${id}/bind`, { contractId, targetChargeId: targetChargeId ?? null }),
            onSuccess: invalidate,
        }),
        split: useMutation({
            mutationFn: ({ id, parts }: { id: number; parts: { contractId: number; amount: number }[] }) => post<PaymentRow[]>(`/api/payments/${id}/split`, { parts }),
            onSuccess: invalidate,
        }),
        refund: useMutation({
            mutationFn: ({ contractId, amount, reason }: { contractId: number; amount: number; reason: string }) =>
                post<RefundView>(`/api/billing/contracts/${contractId}/refunds`, { amount, reason }),
            onSuccess: invalidate,
        }),
        reverse: useMutation({
            mutationFn: ({ id, reason }: { id: number; reason: string }) => post<PaymentRow>(`/api/payments/${id}/reverse`, { reason }),
            onSuccess: invalidate,
        }),
    };
}

/** PAY-11: the reconciliation act of a contract for a period; balances are what the client owes (negative: an overpayment). */
export interface Reconciliation {
    contractId: number;
    contractNumber: string;
    clientName: string;
    clientUnp: string | null;
    currency: string;
    lessorName: string;
    act: {
        from: string;
        to: string;
        opening: number;
        lines: { date: string; document: string; debit: number; credit: number }[];
        debit: number;
        credit: number;
        closing: number;
    };
}

export function useReconciliation(contractId: number, from: string | null, to: string | null) {
    return useQuery({
        queryKey: ["billing", "reconciliation", contractId, from, to],
        queryFn: () => get<Reconciliation>(`/api/billing/contracts/${contractId}/reconciliation?from=${from}&to=${to}`),
        enabled: !!from && !!to && from <= to,
        placeholderData: keepPreviousData,
    });
}
