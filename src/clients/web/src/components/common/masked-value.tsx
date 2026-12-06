import { LockKeyhole } from "lucide-react";

export function MaskedValue({ value, mono }: { value: string; mono?: boolean }) {
    if (!/\*{3,}|•{3,}/.test(value)) return <span className={mono ? "mono" : undefined}>{value}</span>;
    return <span className="aegis-masked mono inline-flex w-fit items-center gap-1.5 whitespace-nowrap border border-zinc-300 px-2 py-px text-xs text-muted-foreground">
        <LockKeyhole size={13} aria-label="Данные скрыты" />
        {value}
    </span>;
}
