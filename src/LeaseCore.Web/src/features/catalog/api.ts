import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { del, get, post, put } from "@/api/client";
import type { AssetType, Characteristic, CharacteristicType, SaveCharacteristic, SchemaVersion } from "@/api/types";

export const typeLabels: Record<CharacteristicType, string> = {
    String: "Строка",
    Integer: "Целое",
    Decimal: "Дробное",
    Boolean: "Да / нет",
    Date: "Дата",
    Dictionary: "Справочник",
    MultiDictionary: "Несколько",
    Money: "Деньги",
};

export function useCharacteristics(includeArchived = false) {
    return useQuery({
        queryKey: ["characteristics", includeArchived],
        queryFn: () => get<Characteristic[]>(`/api/characteristics${includeArchived ? "?includeArchived=true" : ""}`),
    });
}

export function useCharacteristicMutations() {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["characteristics"] });
    return {
        create: useMutation({ mutationFn: (body: SaveCharacteristic) => post<Characteristic>("/api/characteristics", body), onSuccess: invalidate }),
        update: useMutation({
            mutationFn: ({ id, ...body }: SaveCharacteristic & { id: number }) => put<Characteristic>(`/api/characteristics/${id}`, body),
            onSuccess: invalidate,
        }),
        remove: useMutation({ mutationFn: (id: number) => del<void>(`/api/characteristics/${id}`), onSuccess: invalidate }),
        archive: useMutation({
            mutationFn: ({ id, archived }: { id: number; archived: boolean }) =>
                post<Characteristic>(`/api/characteristics/${id}/${archived ? "archive" : "restore"}`),
            onSuccess: invalidate,
        }),
    };
}

export function useAssetTypes() {
    return useQuery({ queryKey: ["asset-types"], queryFn: () => get<AssetType[]>("/api/asset-types") });
}

export function useSchemaVersions(typeId: number | undefined) {
    return useQuery({
        queryKey: ["asset-types", typeId, "versions"],
        queryFn: () => get<SchemaVersion[]>(`/api/asset-types/${typeId}/versions`),
        enabled: !!typeId,
    });
}

export interface DraftItem {
    characteristicId: number;
    required: boolean;
    group: string | null;
    /** CHR-6: Boolean formula over [item.chr.*] and [app.date]. */
    visibleWhen?: string | null;
    requiredWhen?: string | null;
    /** CHR-8: computed value. */
    formula?: string | null;
    /** CHR-6: code of the parent dictionary characteristic. */
    dependsOn?: string | null;
}

export function useAssetTypeMutations() {
    const client = useQueryClient();
    const invalidate = () => Promise.all([client.invalidateQueries({ queryKey: ["asset-types"] }), client.invalidateQueries({ queryKey: ["characteristics"] })]);
    return {
        create: useMutation({
            mutationFn: (body: { code: string; name: string; parentId: number | null }) => post<AssetType>("/api/asset-types", body),
            onSuccess: invalidate,
        }),
        newDraft: useMutation({ mutationFn: (id: number) => post<SchemaVersion>(`/api/asset-types/${id}/draft`), onSuccess: invalidate }),
        saveDraft: useMutation({
            mutationFn: ({ id, items }: { id: number; items: DraftItem[] }) => put<SchemaVersion>(`/api/asset-types/${id}/draft`, { items }),
            onSuccess: invalidate,
        }),
        publish: useMutation({ mutationFn: (id: number) => post<SchemaVersion>(`/api/asset-types/${id}/draft/publish`), onSuccess: invalidate }),
    };
}

export interface TreeNode {
    type: AssetType;
    depth: number;
}

/** Asset types as an indented tree: parents first, children under them, by name. */
export function flattenTree(types: AssetType[]): TreeNode[] {
    const byParent = new Map<number | null, AssetType[]>();
    for (const type of types) {
        const key = type.parentId !== null && types.some((t) => t.id === type.parentId) ? type.parentId : null;
        byParent.set(key, [...(byParent.get(key) ?? []), type]);
    }

    const result: TreeNode[] = [];
    const walk = (parentId: number | null, depth: number) => {
        for (const type of (byParent.get(parentId) ?? []).sort((a, b) => a.name.localeCompare(b.name, "ru"))) {
            result.push({ type, depth });
            walk(type.id, depth + 1);
        }
    };
    walk(null, 0);
    return result;
}
