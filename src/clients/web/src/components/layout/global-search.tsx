import * as React from "react";
import { keepPreviousData } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { Search } from "lucide-react";
import { Input, Modal } from "antd";
import { useApplicationList } from "@/api/generated/origination/origination";
import { usePartyList } from "@/api/generated/parties/parties";
import { formatDate } from "@/lib/format";
import { cn } from "@/lib/utils";
import { useDebounced } from "@/lib/use-debounced";
import { useQuickContractSearch } from "@/features/search/api";

interface Hit {
    key: string;
    group: string;
    title: string;
    detail: string;
    go: () => void;
}

/**
 * SRC-3: Ctrl+K over contracts (number, client, UNP, VIN from the search index), clients and applications.
 * Arrows move, Enter opens, Esc closes; what the user may not see is never offered (ORG-4, ORG-6).
 */
export function GlobalSearch() {
    const [open, setOpen] = React.useState(false);
    const [text, setText] = React.useState("");
    const [active, setActive] = React.useState(0);
    const navigate = useNavigate();
    const q = useDebounced(text.trim(), 200);

    React.useEffect(() => {
        const onKey = (e: KeyboardEvent) => {
            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
                e.preventDefault();
                setOpen((o) => !o);
            }
        };
        window.addEventListener("keydown", onKey);
        return () => window.removeEventListener("keydown", onKey);
    }, []);

    React.useEffect(() => {
        if (!open) setText("");
    }, [open]);

    const enabled = open && q.length >= 2;
    const contracts = useQuickContractSearch(enabled ? q : "");
    const parties = usePartyList({ search: q, pageSize: 5 }, { query: { enabled, placeholderData: keepPreviousData } });
    const applications = useApplicationList({ number: q, pageSize: 5 }, { query: { enabled, placeholderData: keepPreviousData } });

    const close = () => setOpen(false);
    const hits: Hit[] = enabled
        ? [
              ...(contracts.data ?? []).map((c) => ({
                  key: `c${c.id}`,
                  group: "Договоры",
                  title: c.number,
                  detail: `${c.clientName} · ${c.productName} · ${formatDate(c.signedOn)}`,
                  go: () => void navigate({ to: "/contracts/$contractId", params: { contractId: String(c.id) } }),
              })),
              ...(parties.data?.items ?? []).map((p) => ({
                  key: `p${p.id}`,
                  group: "Лица",
                  title: p.displayName,
                  detail: p.unp ? `УНП ${p.unp}` : "",
                  go: () => void navigate({ to: "/parties/$partyId", params: { partyId: String(p.id) } }),
              })),
              ...(applications.data?.items ?? []).map((a) => ({
                  key: `a${a.id}`,
                  group: "Заявления",
                  title: a.number,
                  detail: `${a.clientName ?? "клиент не выбран"} · ${a.productName}`,
                  go: () => void navigate({ to: "/applications/$applicationId", params: { applicationId: String(a.id) } }),
              })),
          ]
        : [];
    const loading = enabled && (contracts.isFetching || parties.isFetching || applications.isFetching);

    React.useEffect(() => setActive(0), [q]);

    const choose = (hit: Hit | undefined) => {
        if (!hit) return;
        close();
        hit.go();
    };

    return (
        <>
            <Input className="aegis-global-search max-w-[440px]" size="small" readOnly role="button"
                aria-label="Глобальный поиск" placeholder="Найти договор, лицо, заявление"
                prefix={<Search size={16} className="text-[#8A93A0]" aria-hidden />}
                suffix={<kbd className="mono border border-[#3B4452] px-1 text-[11px] text-[#8A93A0]">Ctrl K</kbd>}
                data-testid="global-search" onClick={() => setOpen(true)}
                onKeyDown={(event) => {
                    if (event.key === "Enter" || event.key === " ") {
                        event.preventDefault();
                        setOpen(true);
                    }
                }} />
            <Modal open={open} onCancel={close} title="Поиск" width={640} footer={null} destroyOnHidden>
                        <div className="flex items-center gap-2 border-b px-4">
                            <Search className="size-4 text-muted-foreground" aria-hidden />
                            <Input
                                autoFocus
                                role="combobox"
                                aria-expanded={hits.length > 0}
                                aria-controls="global-search-results"
                                aria-activedescendant={hits[active] ? `gs-${hits[active].key}` : undefined}
                                aria-label="Номер договора или заявления, клиент, УНП, VIN"
                                placeholder="Номер договора или заявления, клиент, УНП, VIN"
                                className="h-10 grow"
                                value={text}
                                onChange={(e) => setText(e.target.value)}
                                onKeyDown={(e) => {
                                    if (e.key === "ArrowDown") {
                                        e.preventDefault();
                                        setActive((i) => Math.max(0, Math.min(i + 1, hits.length - 1)));
                                    } else if (e.key === "ArrowUp") {
                                        e.preventDefault();
                                        setActive((i) => Math.max(i - 1, 0));
                                    } else if (e.key === "Enter") {
                                        e.preventDefault();
                                        choose(hits[active]);
                                    }
                                }}
                            />
                        </div>
                        <div id="global-search-results" role="listbox" aria-label="Результаты поиска" className="max-h-[420px] overflow-auto py-1">
                            {!enabled && <p className="px-4 py-6 text-center text-[13px] text-muted-foreground">Введите хотя бы два символа.</p>}
                            {enabled && !loading && hits.length === 0 && <p className="px-4 py-6 text-center text-[13px] text-muted-foreground">Ничего не нашлось.</p>}
                            {hits.map((hit, i) => (
                                <React.Fragment key={hit.key}>
                                    {(i === 0 || hits[i - 1].group !== hit.group) && <div className="px-4 pt-2.5 pb-1 text-xs font-medium text-muted-foreground">{hit.group}</div>}
                                    <div
                                        id={`gs-${hit.key}`}
                                        role="option"
                                        aria-selected={i === active}
                                        className={cn("mx-1 flex cursor-pointer items-baseline gap-3 px-3 py-2 text-sm", i === active && "bg-accent")}
                                        onMouseEnter={() => setActive(i)}
                                        onClick={() => choose(hit)}
                                    >
                                        <span className={cn("font-medium", hit.group !== "Лица" && "font-mono text-[13px]")}>{hit.title}</span>
                                        <span className="truncate text-[13px] text-muted-foreground">{hit.detail}</span>
                                    </div>
                                </React.Fragment>
                            ))}
                        </div>
            </Modal>
        </>
    );
}
