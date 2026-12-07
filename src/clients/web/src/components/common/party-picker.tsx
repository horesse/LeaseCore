import * as React from "react";
import { X } from "lucide-react";
import { usePartyList } from "@/api/generated/parties/parties";
import type { PartyKind, PartyListItem } from "@/api/generated/model";
import { Input } from "@/components/ui/input";
import { useDebounced } from "@/lib/use-debounced";
import { cn } from "@/lib/utils";
import { kindLabels, useParty } from "@/features/parties/api";

/** Which parties fit the place: a client, a partner of a subtype, or anyone. */
export type PartyFit = "Client" | "Supplier" | "Agent" | "Any";

const fitLabels: Record<PartyFit, string> = { Client: "клиент", Supplier: "партнёр-поставщик", Agent: "партнёр-агент", Any: "" };

function fits(party: PartyListItem, fit: PartyFit, kinds?: PartyKind[]): boolean {
    if (kinds && kinds.length > 0 && !kinds.includes(party.kind)) return false;
    if (fit === "Client") return party.roles.some((r) => r.kind === "Client");
    if (fit === "Supplier") return party.roles.some((r) => r.kind === "Partner" && r.partnerKind === "Supplier");
    if (fit === "Agent") return party.roles.some((r) => r.kind === "Partner" && r.partnerKind === "Agent");
    return true;
}

/**
 * Finds a party by name or UNP among those the user sees (ORG-4) and holds its id. Only parties with the role the place
 * needs are offered; the server checks the same on submit (APP-4).
 */
export function PartyPicker({
    id,
    label,
    value,
    onChange,
    fit = "Any",
    kinds,
    disabled,
    invalid,
}: {
    id: string;
    label: string;
    value: number | null | undefined;
    onChange: (id: number | null) => void;
    fit?: PartyFit;
    kinds?: PartyKind[];
    disabled?: boolean;
    invalid?: boolean;
}) {
    const selected = useParty(value ?? undefined);
    const [text, setText] = React.useState("");
    const [open, setOpen] = React.useState(false);
    const term = useDebounced(text.trim());
    const role = fit === "Client" ? "Client" : fit === "Any" ? "" : "Partner";
    const results = usePartyList(
        { search: term || undefined, role: role || undefined, page: 1, pageSize: 50 },
        { query: { enabled: open && value == null } },
    );
    const options = (results.data?.items ?? []).filter((p) => fits(p, fit, kinds)).slice(0, 8);

    if (value != null) {
        const party = selected.data;
        return (
            <div
                className={cn(
                    "flex h-10 items-center gap-2 border bg-card px-3 text-[13px] leading-4",
                    invalid && "border-destructive",
                    disabled && "bg-zinc-50",
                )}
                data-testid={`${id}-selected`}
            >
                <div className="flex min-w-0 grow flex-col">
                    <span id={id} className="truncate" aria-label={label} title={party?.displayName}>{party?.displayName ?? "…"}</span>
                    {party && <span className="truncate text-xs leading-4 text-muted-foreground">{party.unp ? <>УНП <span className="mono">{party.unp}</span></> : kindLabels[party.kind]}</span>}
                </div>
                {!disabled && (
                    <button type="button" className="shrink-0 text-muted-foreground hover:text-foreground" aria-label={`Очистить: ${label}`} onClick={() => onChange(null)}>
                        <X className="size-4" />
                    </button>
                )}
            </div>
        );
    }

    return (
        <div className="relative">
            <Input
                id={id}
                aria-label={label}
                role="combobox"
                aria-expanded={open}
                aria-invalid={invalid || undefined}
                autoComplete="off"
                disabled={disabled}
                placeholder={`Найти по названию или УНП${fitLabels[fit] ? ` (${fitLabels[fit]})` : ""}`}
                value={text}
                onChange={(e) => {
                    setText(e.target.value);
                    setOpen(true);
                }}
                onFocus={() => setOpen(true)}
                onBlur={() => setTimeout(() => setOpen(false), 150)}
            />
            {open && (
                <div role="listbox" aria-label={label} className="absolute z-20 mt-1 max-h-72 w-full overflow-auto border bg-popover p-1">
                    {results.isLoading ? (
                        <div className="px-2 py-1.5 text-[13px] text-muted-foreground">Ищу…</div>
                    ) : options.length === 0 ? (
                        <div className="px-2 py-1.5 text-[13px] text-muted-foreground">
                            {fit === "Any" ? "Ничего не нашлось" : `Нет подходящих лиц: нужна роль «${fitLabels[fit]}»`}
                        </div>
                    ) : (
                        options.map((p) => (
                            <button
                                key={p.id}
                                type="button"
                                role="option"
                                aria-selected={false}
                                className="flex w-full items-center justify-between gap-3 px-2 py-1.5 text-left text-[13px] hover:bg-zinc-100"
                                onMouseDown={(e) => e.preventDefault()}
                                onClick={() => {
                                    onChange(p.id);
                                    setText("");
                                    setOpen(false);
                                }}
                            >
                                <span className="min-w-0 wrap-anywhere">{p.displayName}</span>
                                <span className="shrink-0 text-xs text-muted-foreground">{p.unp ? `УНП ${p.unp}` : kindLabels[p.kind]}</span>
                            </button>
                        ))
                    )}
                </div>
            )}
        </div>
    );
}
