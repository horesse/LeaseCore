import { ArrowDown, ArrowUp } from "lucide-react";
import { TableHead } from "@/components/ui/table";
import { cn } from "@/lib/utils";

/**
 * SRC-1: a column header that sorts the register. The first click sorts in <paramref>first</paramref> order (descending
 * unless said otherwise), the next one reverses it.
 */
export function SortHead<T extends string>({
    label,
    field,
    sort,
    ascending,
    onSort,
    first = "desc",
    className,
}: {
    label: string;
    field: T;
    /** The column the register is sorted by now, the default included. */
    sort: T | undefined;
    ascending: boolean;
    onSort: (field: T, ascending: boolean) => void;
    first?: "asc" | "desc";
    className?: string;
}) {
    const active = sort === field;
    return (
        <TableHead className={className} aria-sort={active ? (ascending ? "ascending" : "descending") : undefined}>
            <button
                type="button"
                className={cn("inline-flex items-center gap-1 hover:text-foreground", active && "text-foreground")}
                onClick={() => onSort(field, active ? !ascending : first === "asc")}
            >
                {label}
                {active && (ascending ? <ArrowUp className="size-3.5" aria-hidden /> : <ArrowDown className="size-3.5" aria-hidden />)}
            </button>
        </TableHead>
    );
}
