import { useMutation, useQueryClient, type QueryKey } from "@tanstack/react-query";
import { useContractGetPaymentMethods } from "@/api/generated/contracts/contracts";
import { unitPaymentReset, unitPaymentSave, useUnitPaymentGet } from "@/api/generated/org-units/org-units";
import { getProductPaymentGetQueryKey, useProductPaymentSave } from "@/api/generated/products/products";
import type { PaymentExclusion, PaymentMethod, PaymentMethodKind, PaymentUse, SaveUnitPaymentRequest } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";

// ORG-16: the shapes of a unit's settings, under the names the org structure screen uses.
export type { PaymentMethod, SaveUnitPaymentRequest as SaveUnitPayment, UnitPaymentDto as UnitPayment } from "@/api/generated/model";

export const currencies = ["BYN", "EUR", "USD"];

export const useLabels: Record<PaymentUse, { name: string; hint: string }> = {
    Erip: { name: "ЕРИП", hint: "Путь и код услуги берутся у подразделения договора" },
    Transfer: { name: "Банковский перевод в валюте договора", hint: "Счёт подразделения в той же валюте, что и договор" },
    ConvertedTransfer: { name: "Банковский перевод с пересчётом", hint: "Счёт в другой валюте, например BYN для договоров в EUR и USD" },
};

export const exclusionLabels: Record<NonNullable<PaymentExclusion>, string> = {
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

/** Every contract's «Как оплатить»: `["api", "contracts", id, "payment-methods"]`. */
const isContractPayment = (key: QueryKey) => key[0] === "api" && key[1] === "contracts" && key[3] === "payment-methods";

/** ORG-16: own settings of a unit or those of its nearest ancestor. */
export function useUnitPayment(unitId: number | undefined) {
    return useUnitPaymentGet(unitId ?? 0, { query: { enabled: unitId !== undefined } });
}

export function useUnitPaymentMutations(unitId: number) {
    const client = useQueryClient();
    const invalidate = useInvalidate();
    const done = () => {
        // A change reaches the units below and every contract's «Как оплатить».
        void invalidate("/api/org-units");
        void client.invalidateQueries({ predicate: (query) => isContractPayment(query.queryKey) });
    };
    return {
        save: useMutation({ mutationFn: (body: SaveUnitPaymentRequest) => unitPaymentSave(unitId, body), onSuccess: done }),
        inherit: useMutation({ mutationFn: () => unitPaymentReset(unitId), onSuccess: done }),
    };
}

/** PRD-8: saves what the product changes in the methods of the units. */
export function useProductPaymentMutation(productId: number) {
    const client = useQueryClient();
    return useProductPaymentSave({
        mutation: {
            onSuccess: (data) => {
                client.setQueryData(getProductPaymentGetQueryKey(productId), data);
                void client.invalidateQueries({ predicate: (query) => isContractPayment(query.queryKey) });
            },
        },
    });
}

/** PRD-8: how to pay a contract. */
export function useContractPayment(contractId: number | undefined) {
    return useContractGetPaymentMethods(contractId ?? 0, { query: { enabled: contractId !== undefined } });
}
