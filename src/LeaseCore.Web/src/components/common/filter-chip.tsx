import * as React from "react";
import { Plus, X } from "lucide-react";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { cn } from "@/lib/utils";

/**
 * A filter above a register (design «Реестр договоров», G5Import): dashed «+ Статус» while empty, «Статус: Разнесён ×»
 * once set. The choice opens in a popover under the chip.
 */
export function FilterChip({
    label,
    value,
    onClear,
    children,
    className,
}: {
    label: string;
    /** What the filter is set to, or null when it is not set. */
    value: string | null;
    onClear: () => void;
    /** The popover's content; gets a function that closes it. */
    children: (close: () => void) => React.ReactNode;
    className?: string;
}) {
    const [open, setOpen] = React.useState(false);
    return (
        <Popover open={open} onOpenChange={setOpen}>
            {value === null ? (
                <PopoverTrigger
                    className={cn("flex h-8 items-center gap-1.5 rounded-lg border border-dashed border-zinc-300 bg-background px-2.5 text-[13px] hover:bg-zinc-50", className)}
                >
                    <Plus className="size-3.5" aria-hidden />
                    {label}
                </PopoverTrigger>
            ) : (
                <span className={cn("flex h-8 items-center rounded-lg border bg-zinc-100 text-[13px]", className)} data-testid="filter-chip">
                    <PopoverTrigger className="flex h-full items-center gap-1.5 rounded-l-lg pr-1 pl-2.5 hover:bg-zinc-200/60">
                        <span className="text-muted-foreground">{label}:</span>
                        {value}
                    </PopoverTrigger>
                    <button type="button" aria-label={`Убрать фильтр «${label}»`} className="flex h-full items-center rounded-r-lg pr-2 pl-1 text-muted-foreground hover:bg-zinc-200/60" onClick={onClear}>
                        <X className="size-3.5" />
                    </button>
                </span>
            )}
            <PopoverContent aria-label={label}>{children(() => setOpen(false))}</PopoverContent>
        </Popover>
    );
}

/** One option in a chip's popover. */
export function FilterOption({ selected, onSelect, children }: { selected?: boolean; onSelect: () => void; children: React.ReactNode }) {
    return (
        <button
            type="button"
            role="menuitemradio"
            aria-checked={!!selected}
            className={cn("flex h-8 w-full items-center rounded-md px-2 text-left text-[13px] hover:bg-zinc-100", selected && "bg-zinc-100 font-medium")}
            onClick={onSelect}
        >
            {children}
        </button>
    );
}
