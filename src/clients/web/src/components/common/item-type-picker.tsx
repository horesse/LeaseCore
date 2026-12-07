import { cn } from "@/lib/utils";

interface ItemType {
    key: string;
    name: string;
}

export function groupItemsByType<T>(items: readonly T[], typeOf: (item: T) => ItemType) {
    const groups = new Map<string, ItemType & { items: T[] }>();
    for (const item of items) {
        const type = typeOf(item);
        const group = groups.get(type.key);
        if (group) group.items.push(item);
        else groups.set(type.key, { ...type, items: [item] });
    }

    return [...groups.values()];
}

export function ItemTypePicker({ groups, active, onSelect }: {
    groups: readonly (ItemType & { items: readonly unknown[] })[];
    active: string | undefined;
    onSelect: (key: string) => void;
}) {
    if (groups.length < 2) return null;
    return <div role="group" aria-label="Виды имущества" className="flex flex-wrap gap-2">
        {groups.map(({ key, name, items }) => <button key={key} type="button" aria-pressed={key === active}
            className={cn("flex items-center gap-2 border px-3 py-2 text-sm font-medium hover:bg-secondary",
                key === active ? "border-blue-300 bg-blue-50 text-blue-900" : "bg-card")}
            onClick={() => onSelect(key)}>
            {name}
            <span className="rounded bg-secondary px-1.5 font-mono text-xs">{items.length}</span>
        </button>)}
    </div>;
}
