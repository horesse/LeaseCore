import * as React from "react";
import { Link, Navigate } from "@tanstack/react-router";
import { Plus, Search } from "lucide-react";
import { useNsiSummary } from "@/api/generated/reference-data/reference-data";
import { cn } from "@/lib/utils";
import { Permissions, useSession } from "@/lib/session";
import { NewDictionaryModal } from "./dictionary-dialogs";
import { plural } from "./api";

/** What the panel shows as the current page: one of the series by date, or a dictionary by its code. */
export type NsiPage = "rates" | "indexes" | "calendar" | { dictionary: string };

const linkClass = (active: boolean) =>
    cn(
        "flex h-8 items-center justify-between gap-2 rounded-md px-2.5 text-[13px] text-zinc-700 hover:bg-zinc-100",
        active && "bg-card font-semibold text-foreground shadow-[0_1px_2px_rgba(0,0,0,0.06)] hover:bg-card",
    );

/**
 * Design NsiSide: the panel of НСИ. On top the values that change by date (rates, indexes, the calendar), then every
 * dictionary with the count of entries in force, a search over them and «Новый справочник» at the bottom.
 */
function NsiSide({ active }: { active: NsiPage }) {
    const summary = useNsiSummary().data;
    const { has } = useSession();
    const [q, setQ] = React.useState("");
    const [creating, setCreating] = React.useState(false);
    const text = q.trim().toLowerCase();
    const dictionaries = (summary?.dictionaries ?? []).filter((d) => !text || d.name.toLowerCase().includes(text) || d.code.includes(text));
    const series = [
        { key: "rates", label: "Курсы валют", to: "/reference/rates", note: summary ? `${summary.currencies} ${plural(summary.currencies, "валюта", "валюты", "валют")}` : "" },
        { key: "indexes", label: "Индексы ставок", to: "/reference/indexes", note: summary ? String(summary.indexes) : "" },
        { key: "calendar", label: "Производственный календарь", to: "/reference/calendar", note: "" },
    ] as const;

    return (
        <aside aria-label="Разделы НСИ" className="flex w-60 shrink-0 flex-col gap-3.5 border-r bg-zinc-50 px-3 pt-5 pb-6">
            <h2 className="px-1 text-[15px] font-semibold">НСИ</h2>
            <label className="flex h-8 items-center gap-2 rounded-md border px-2.5 text-[13px] text-muted-foreground">
                <Search className="size-3.5 shrink-0" aria-hidden />
                <input
                    aria-label="Найти справочник"
                    placeholder="Найти справочник"
                    className="w-full bg-transparent text-foreground outline-none placeholder:text-muted-foreground"
                    value={q}
                    onChange={(e) => setQ(e.target.value)}
                />
            </label>
            <div className="flex flex-col gap-px">
                <span className="px-2.5 pt-1 pb-1.5 text-xs font-medium text-muted-foreground">Значения по датам</span>
                {series.map((s) => (
                    <Link key={s.key} to={s.to} search={{} as never} aria-current={active === s.key ? "page" : undefined} className={linkClass(active === s.key)}>
                        <span>{s.label}</span>
                        <span className="text-xs font-normal text-muted-foreground">{s.note}</span>
                    </Link>
                ))}
            </div>
            <div className="flex min-h-0 flex-col gap-px">
                <span className="px-2.5 pt-1 pb-1.5 text-xs font-medium text-muted-foreground">Справочники</span>
                {dictionaries.map((d) => {
                    const on = typeof active === "object" && active.dictionary === d.code;
                    return (
                        <Link
                            key={d.code}
                            to="/reference/dictionaries/$code"
                            params={{ code: d.code }}
                            search={{} as never}
                            aria-current={on ? "page" : undefined}
                            className={cn(linkClass(on), d.isArchived && "text-muted-foreground")}
                        >
                            <span className="truncate">{d.name}</span>
                            <span className="text-xs font-normal text-muted-foreground tabular-nums">{d.entries}</span>
                        </Link>
                    );
                })}
                {summary && dictionaries.length === 0 && <p className="px-2.5 py-1 text-[13px] text-muted-foreground">Не нашлось</p>}
            </div>
            {has(Permissions.ReferenceWrite) && (
                <button type="button" className="flex h-8 items-center gap-1.5 rounded-md px-2.5 text-[13px] font-medium text-zinc-700 hover:bg-zinc-100" onClick={() => setCreating(true)}>
                    <Plus className="size-3.5" aria-hidden />
                    Новый справочник
                </button>
            )}
            <NewDictionaryModal open={creating} onClose={() => setCreating(false)} />
        </aside>
    );
}

/** A page of НСИ: the panel on the left, the page on the right. */
export function NsiLayout({ active, children }: { active: NsiPage; children: React.ReactNode }) {
    return (
        <div className="flex min-h-[calc(100vh-56px)]">
            <NsiSide active={active} />
            <div className="flex min-w-0 grow flex-col gap-[18px] px-8 pt-6 pb-8">{children}</div>
        </div>
    );
}

/** «НСИ» in the menu: the rates open first, as in the design. */
export function NsiHome() {
    return <Navigate to="/reference/rates" search={{} as never} replace />;
}
