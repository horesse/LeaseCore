import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { del, get, put } from "@/api/client";

/** ORG-16: how a client pays: ЕРИП (always in BYN) or a bank transfer to an account of the company. */
export type PaymentMethodKind = "Erip" | "BankTransfer";

/** PRD-8: what a method is on a contract; a product may turn a use off for the methods of the units. */
export type PaymentUse = "Erip" | "Transfer" | "ConvertedTransfer";

/** PRD-8: what happens to a payment not in the contract currency. */
export type ForeignCurrencyRule = "Convert" | "ContractCurrencyOnly";

export type PaymentExclusion = "OtherContractCurrency" | "ForeignCurrencyNotAccepted" | "DisabledByProduct";

export interface PaymentMethod {
    kind: PaymentMethodKind;
    /** The currency the client pays in. */
    currency: string;
    /** The currencies of the contracts the method is for. */
    contractCurrencies: string[];
    eripPath?: string | null;
    eripServiceCode?: string | null;
    account?: string | null;
    bankName?: string | null;
    bic?: string | null;
    title?: string | null;
}

export const currencies = ["BYN", "EUR", "USD"];

export const useLabels: Record<PaymentUse, { name: string; hint: string }> = {
    Erip: { name: "ЕРИП", hint: "Путь и код услуги берутся у подразделения договора" },
    Transfer: { name: "Банковский перевод в валюте договора", hint: "Счёт подразделения в той же валюте, что и договор" },
    ConvertedTransfer: { name: "Банковский перевод с пересчётом", hint: "Счёт в другой валюте, например BYN для договоров в EUR и USD" },
};

export const exclusionLabels: Record<PaymentExclusion, string> = {
    OtherContractCurrency: "не для договоров в этой валюте",
    ForeignCurrencyNotAccepted: "продукт принимает только валюту договора",
    DisabledByProduct: "выключен продуктом",
};

export const emptyMethod = (kind: PaymentMethodKind): PaymentMethod =>
    kind === "Erip"
        ? { kind, currency: "BYN", contractCurrencies: [...currencies], eripPath: "", eripServiceCode: "" }
        : { kind, currency: "BYN", contractCurrencies: ["BYN"], account: "", bankName: "", bic: "" };

/** «BY32 DEMO 3012 …»: an account in groups of four for reading. */
export const formatIban = (iban: string | null | undefined) => (iban ?? "").replace(/(.{4})(?=.)/g, "$1 ");

/** One line for a method: where to pay. */
export function describeMethod(m: PaymentMethod): string {
    return m.kind === "Erip" ? `ЕРИП · ${m.eripPath} · код ${m.eripServiceCode}` : `${formatIban(m.account)} · ${m.bankName}`;
}

/** ORG-16: own settings of a unit or those of its nearest ancestor. */
export interface UnitPayment {
    unitId: number;
    own: boolean;
    sourceUnitId: number | null;
    sourceUnitName: string | null;
    recipient: string | null;
    recipientUnp: string | null;
    purposeTemplate: string;
    methods: PaymentMethod[];
}

export interface SaveUnitPayment {
    recipient: string;
    recipientUnp: string;
    purposeTemplate: string;
    methods: PaymentMethod[];
}

export function useUnitPayment(unitId: number | undefined) {
    return useQuery({ queryKey: ["org-units", unitId, "payment"], queryFn: () => get<UnitPayment>(`/api/org-units/${unitId}/payment`), enabled: unitId !== undefined });
}

export function useUnitPaymentMutations(unitId: number | undefined) {
    const client = useQueryClient();
    const done = () => {
        // A change reaches the units below and every contract's «Как оплатить».
        void client.invalidateQueries({ queryKey: ["org-units"] });
        void client.invalidateQueries({ queryKey: ["contract-payment"] });
    };
    return {
        save: useMutation({ mutationFn: (body: SaveUnitPayment) => put<UnitPayment>(`/api/org-units/${unitId}/payment`, body), onSuccess: done }),
        inherit: useMutation({ mutationFn: () => del<UnitPayment>(`/api/org-units/${unitId}/payment`), onSuccess: done }),
    };
}

/** PRD-8: what the product changes in the methods of the units. */
export interface ProductPayment {
    disabledUses: PaymentUse[];
    extras: PaymentMethod[];
    foreignCurrency: ForeignCurrencyRule;
}

export function useProductPayment(productId: number) {
    return useQuery({ queryKey: ["products", productId, "payment"], queryFn: () => get<ProductPayment>(`/api/products/${productId}/payment`) });
}

export function useProductPaymentMutation(productId: number) {
    const client = useQueryClient();
    return useMutation({
        mutationFn: (body: ProductPayment) => put<ProductPayment>(`/api/products/${productId}/payment`, body),
        onSuccess: (data) => {
            client.setQueryData(["products", productId, "payment"], data);
            void client.invalidateQueries({ queryKey: ["contract-payment"] });
        },
    });
}

export interface ResolvedPaymentMethod {
    method: PaymentMethod;
    origin: "Unit" | "Product";
    use: PaymentUse;
    excluded: PaymentExclusion | null;
}

/** PRD-8: how to pay a contract. */
export interface ContractPayment {
    contractId: number;
    number: string;
    currency: string;
    sourceUnitId: number | null;
    sourceUnitName: string | null;
    recipient: string | null;
    recipientUnp: string | null;
    purpose: string;
    foreignCurrency: ForeignCurrencyRule;
    methods: ResolvedPaymentMethod[];
}

export function useContractPayment(contractId: number | undefined) {
    return useQuery({
        queryKey: ["contract-payment", contractId],
        queryFn: () => get<ContractPayment>(`/api/contracts/${contractId}/payment-methods`),
        enabled: contractId !== undefined,
    });
}
