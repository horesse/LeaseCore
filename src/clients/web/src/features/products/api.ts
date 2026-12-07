import { useQuery } from "@tanstack/react-query";
import { apiFetch } from "@/api/client";
import {
    getProductVersionFormSchemaQueryKey,
    getProductVersionFormSchemaUrl,
    productVersionEvaluate,
    useProductArchiveVersion,
    useProductCopy,
    useProductCreate,
    useProductDiff,
    useProductDiscardDraft,
    useProductGetVersion,
    useProductList,
    useProductOpenDraft,
    useProductPublishDraft,
    useProductSaveDraft,
    useProductUpdate,
    useProductVersionVariables,
} from "@/api/generated/products/products";
import type { ApplicationForm, ApplicationTerms, EligibilityRule, ProductTerms } from "@/api/generated/model";
import { apiKey, useInvalidate } from "@/api/query";
import type { FormSchema } from "@/components/schema-form/schema-form";

/**
 * A version's terms and form as the screens hold them: every part present. The API always sends them, but the C#
 * records give these properties defaults, so the OpenAPI document marks them optional; {@link completeTerms} and
 * {@link draftOf} check that they came and narrow the type once, where a version enters the screen.
 */
export type Terms = Required<ProductTerms>;
export type Form = Required<ApplicationForm>;

/** What the editor tabs change and «Сохранить» sends (PUT /api/products/{id}/draft). */
export interface Draft {
    terms: Terms;
    form: Form;
    rules: EligibilityRule[];
}

function sent<T>(value: T | undefined, name: string): T {
    if (value === undefined) throw new Error(`The API sent a product version without ${name}`);
    return value;
}

export function completeTerms(terms: ProductTerms): Terms {
    return {
        assetTypeIds: sent(terms.assetTypeIds, "terms.assetTypeIds"),
        clientTypes: sent(terms.clientTypes, "terms.clientTypes"),
        currencies: sent(terms.currencies, "terms.currencies"),
        termMonths: sent(terms.termMonths, "terms.termMonths"),
        advancePercent: sent(terms.advancePercent, "terms.advancePercent"),
        amounts: sent(terms.amounts, "terms.amounts"),
        rate: sent(terms.rate, "terms.rate"),
        advance: sent(terms.advance, "terms.advance"),
        commission: sent(terms.commission, "terms.commission"),
        scheduleTypes: sent(terms.scheduleTypes, "terms.scheduleTypes"),
        seasonalCoefficients: sent(terms.seasonalCoefficients, "terms.seasonalCoefficients"),
        buyoutPercent: sent(terms.buyoutPercent, "terms.buyoutPercent"),
        vatPercent: sent(terms.vatPercent, "terms.vatPercent"),
        exchangeRateMarkupPercent: sent(terms.exchangeRateMarkupPercent, "terms.exchangeRateMarkupPercent"),
        allocationStrategy: sent(terms.allocationStrategy, "terms.allocationStrategy"),
        penaltyRatePerDay: sent(terms.penaltyRatePerDay, "terms.penaltyRatePerDay"),
        agentFeePercent: sent(terms.agentFeePercent, "terms.agentFeePercent"),
        contractNumberMask: sent(terms.contractNumberMask, "terms.contractNumberMask"),
    };
}

/** The editable part of a version, complete. */
export function draftOf(version: { terms: ProductTerms; form: ApplicationForm; rules: EligibilityRule[] }): Draft {
    return {
        terms: completeTerms(version.terms),
        form: {
            sections: sent(version.form.sections, "form.sections"),
            extraFields: sent(version.form.extraFields, "form.extraFields"),
            options: version.form.options ?? {},
        },
        rules: version.rules,
    };
}

/** The product register: every product with its active version. */
export function useProducts() {
    return useProductList();
}

/** One version with FRM-4 problems (for a draft); waits for the number. */
export function useProductVersion(productId: number, number: number | undefined) {
    return useProductGetVersion(productId, number ?? 0, { query: { enabled: number !== undefined } });
}

/** FRM-2: the variables, functions and tables a version's formulas may use; waits for the version. */
export function useVariables(versionId: number | undefined) {
    return useProductVersionVariables(versionId ?? 0, { query: { enabled: versionId !== undefined } });
}

/**
 * PRD-5: the application form of a version, waits for the version. The API sends the schema as free JSON (the
 * OpenAPI document has no body for it), so it is read through the generated client's fetch as the form's own shape.
 */
export function useFormSchema(versionId: number | undefined) {
    return useQuery({
        queryKey: getProductVersionFormSchemaQueryKey(versionId ?? 0),
        queryFn: ({ signal }) => apiFetch<FormSchema>(getProductVersionFormSchemaUrl(versionId ?? 0), { signal }),
        enabled: versionId !== undefined,
    });
}

export function useProductMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/products", "/api/product-versions") };
    return {
        create: useProductCreate({ mutation }),
        copy: useProductCopy({ mutation }),
        rename: useProductUpdate({ mutation }),
        newDraft: useProductOpenDraft({ mutation }),
        save: useProductSaveDraft({ mutation }),
        publish: useProductPublishDraft({ mutation }),
        deleteDraft: useProductDiscardDraft({ mutation }),
        archive: useProductArchiveVersion({ mutation }),
    };
}

/** PRD-6: what changed between two versions. */
export function useVersionDiff(productId: number, from: number | undefined, to: number | undefined) {
    return useProductDiff(productId, { from, to }, { query: { enabled: from !== undefined && to !== undefined && from !== to } });
}

/** FRM-6: the terms a version gives a sample application («Проверка на примере»). */
export function useEvaluation(versionId: number | undefined, terms: ApplicationTerms | null) {
    return useQuery({
        queryKey: [...apiKey`/api/product-versions/${versionId}/evaluate`, terms],
        queryFn: ({ signal }) => productVersionEvaluate(versionId!, terms!, { signal }),
        enabled: versionId !== undefined && terms !== null,
        staleTime: 60_000,
        placeholderData: (previous) => previous,
    });
}

export const clientTypeLabels = { Individual: "Физлицо", Entrepreneur: "ИП", Organization: "Юрлицо" } as const;
export const scheduleTypeLabels = { Annuity: "Аннуитетный", Differentiated: "Дифференцированный", Seasonal: "Сезонный" } as const;
export const pricingKindLabels = { Fixed: "Фиксированная", IndexMargin: "Индекс + маржа", Formula: "Формула" } as const;
export const allocationLabels = { PenaltiesOverdueCurrent: "Пени → просроченные → текущие", ByPurpose: "По назначению платежа" } as const;
export const sectionLabels = {
    Client: "Клиент",
    Items: "Предметы лизинга",
    Terms: "Условия",
    Participants: "Участники",
    Files: "Файлы",
    Extra: "Дополнительные поля",
} as const;
export const sectionNotes = {
    Client: "всегда",
    Items: "поля из схемы вида",
    Terms: "срок, аванс, график",
    Participants: "поставщик, поручитель",
    Files: "документы клиента",
    Extra: "характеристики из каталога",
} as const;

/** Variables a formula uses: [name] tokens. */
export function variablesOf(expression: string | null | undefined): string[] {
    return [...new Set([...(expression ?? "").matchAll(/\[([A-Za-z0-9_.]+)\]/g)].map((m) => m[1]))];
}
