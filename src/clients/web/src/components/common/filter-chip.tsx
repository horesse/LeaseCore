import { useState, type ReactNode } from "react";
import { Button, Popover } from "antd";
import { ChevronDown, X } from "lucide-react";
import { cn } from "@/lib/utils";

export function FilterChip({ label, value, onClear, children, className }: {
    label: string;
    value: string | null;
    onClear: () => void;
    children: (close: () => void) => ReactNode;
    className?: string;
}) {
    const [open, setOpen] = useState(false);
    return (
        <div className={cn("flex items-center", className)} data-testid={value === null ? undefined : "filter-chip"}>
            <Popover open={open} onOpenChange={setOpen} trigger="click" placement="bottomLeft"
                content={<div role="group" aria-label={label}>{children(() => setOpen(false))}</div>}>
                <Button size="small" aria-expanded={open} className={cn(value !== null && "aegis-filter-active")}
                    icon={<ChevronDown size={14} />} iconPosition="end">
                    {value === null ? label : `${label}: ${value}`}
                </Button>
            </Popover>
            {value !== null && <Button size="small" type="text" icon={<X size={14} />} className="aegis-icon-button"
                aria-label={`Убрать фильтр «${label}»`} onClick={onClear} />}
        </div>
    );
}

export function FilterOption({ selected, onSelect, children }: { selected?: boolean; onSelect: () => void; children: ReactNode }) {
    return <Button type="text" size="small" role="menuitemradio" aria-checked={!!selected} onClick={onSelect}
        className={cn("w-full justify-start", selected && "aegis-filter-active")}>{children}</Button>;
}
