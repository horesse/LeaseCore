import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { del, get, post, put } from "@/api/client";
import type {
    ApplicationForm,
    ApplicationTermsInput,
    EligibilityRule,
    FormSchema,
    FormulaType,
    Product,
    ProductTerms,
    ProductTermsEvaluation,
    ProductVersion,
    SandboxResult,
    VariableCatalog,
    VersionChange,
} from "@/api/types";

export function useProducts() {
    return useQuery({ queryKey: ["products"], queryFn: () => get<Product[]>("/api/products") });
}

export function useProductVersions(productId: number) {
    return useQuery({ queryKey: ["products", productId, "versions"], queryFn: () => get<ProductVersion[]>(`/api/products/${productId}/versions`) });
}

/** One version with FRM-4 problems (for a draft). */
export function useProductVersion(productId: number, number: number | undefined) {
    return useQuery({
        queryKey: ["products", productId, "versions", number],
        queryFn: () => get<ProductVersion>(`/api/products/${productId}/versions/${number}`),
        enabled: number !== undefined,
    });
}

export function useVariables(versionId: number | undefined) {
    return useQuery({
        queryKey: ["product-versions", versionId, "variables"],
        queryFn: () => get<VariableCatalog>(`/api/product-versions/${versionId}/variables`),
        enabled: versionId !== undefined,
    });
}

export function useFormSchema(versionId: number | undefined) {
    return useQuery({
        queryKey: ["product-versions", versionId, "form-schema"],
        queryFn: () => get<FormSchema>(`/api/product-versions/${versionId}/form-schema`),
        enabled: versionId !== undefined,
    });
}

export interface SaveDraft {
    terms: ProductTerms;
    form: ApplicationForm;
    rules: EligibilityRule[];
}

export function useProductMutations(productId?: number) {
    const client = useQueryClient();
    const invalidate = async () => {
        await client.invalidateQueries({ queryKey: ["products"] });
        await client.invalidateQueries({ queryKey: ["product-versions"] });
    };
    return {
        create: useMutation({ mutationFn: (body: { code: string; name: string }) => post<Product>("/api/products", body), onSuccess: invalidate }),
        copy: useMutation({
            mutationFn: (body: { code: string; name: string; fromVersion: number | null }) => post<Product>(`/api/products/${productId}/copy`, body),
            onSuccess: invalidate,
        }),
        rename: useMutation({ mutationFn: (name: string) => put<void>(`/api/products/${productId}`, { name }), onSuccess: invalidate }),
        newDraft: useMutation({ mutationFn: () => post<ProductVersion>(`/api/products/${productId}/draft`), onSuccess: invalidate }),
        save: useMutation({ mutationFn: (body: SaveDraft) => put<ProductVersion>(`/api/products/${productId}/draft`, body), onSuccess: invalidate }),
        publish: useMutation({
            mutationFn: (body: { validFrom: string; validTo: string | null }) => post<ProductVersion>(`/api/products/${productId}/draft/publish`, body),
            onSuccess: invalidate,
        }),
        deleteDraft: useMutation({ mutationFn: () => del<void>(`/api/products/${productId}/draft`), onSuccess: invalidate }),
        archive: useMutation({ mutationFn: (number: number) => post<ProductVersion>(`/api/products/${productId}/versions/${number}/archive`), onSuccess: invalidate }),
    };
}

/** PRD-6: what changed between two versions. */
export function useVersionDiff(productId: number, from: number | undefined, to: number | undefined) {
    return useQuery({
        queryKey: ["product-versions", productId, "diff", from, to],
        queryFn: () => get<VersionChange[]>(`/api/products/${productId}/diff?from=${from}&to=${to}`),
        enabled: from !== undefined && to !== undefined && from !== to,
    });
}

export function useSandbox(versionId: number | undefined) {
    return useMutation({
        mutationFn: (body: { expression: string; resultType: FormulaType | null; values: Record<string, unknown> }) =>
            post<SandboxResult>(`/api/product-versions/${versionId}/sandbox`, body),
    });
}

/** FRM-6: the terms a version gives a sample application («Проверка на примере»). */
export function useEvaluation(versionId: number | undefined, terms: ApplicationTermsInput | null) {
    return useQuery({
        queryKey: ["product-versions", versionId, "evaluate", terms],
        queryFn: () => post<ProductTermsEvaluation>(`/api/product-versions/${versionId}/evaluate`, terms),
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
