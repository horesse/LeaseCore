import { useMutation } from "@tanstack/react-query";
import {
    characteristicArchive,
    characteristicRestore,
    useAssetTypeCreate,
    useAssetTypeOpenDraft,
    useAssetTypePublishDraft,
    useAssetTypeSaveDraft,
    useAssetTypeVersions,
    useCharacteristicCreate,
    useCharacteristicDelete,
    useCharacteristicList,
    useCharacteristicUpdate,
} from "@/api/generated/catalog/catalog";
import type { AssetTypeDto as AssetType, CharacteristicType } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";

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

/** CHR-1: the catalog of characteristics, with the archived ones on request. */
export function useCharacteristics(includeArchived = false) {
    return useCharacteristicList(includeArchived ? { includeArchived } : undefined);
}

export function useCharacteristicMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/characteristics") };
    return {
        create: useCharacteristicCreate({ mutation }),
        update: useCharacteristicUpdate({ mutation }),
        remove: useCharacteristicDelete({ mutation }),
        /** Archives or restores: one action of the UI, two endpoints. */
        archive: useMutation({
            mutationFn: ({ id, archived }: { id: number; archived: boolean }) => (archived ? characteristicArchive(id) : characteristicRestore(id)),
            ...mutation,
        }),
    };
}

/** CHR-3: the schema versions of a type; waits for the type. */
export function useSchemaVersions(typeId: number | undefined) {
    return useAssetTypeVersions(typeId ?? 0, { query: { enabled: !!typeId } });
}

export function useAssetTypeMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/asset-types", "/api/characteristics") };
    return {
        create: useAssetTypeCreate({ mutation }),
        newDraft: useAssetTypeOpenDraft({ mutation }),
        saveDraft: useAssetTypeSaveDraft({ mutation }),
        publish: useAssetTypePublishDraft({ mutation }),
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
