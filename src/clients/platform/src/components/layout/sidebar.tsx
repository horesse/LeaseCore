import { Link, useRouterState } from "@tanstack/react-router";
import { Building2, CreditCard, Database, House, ScrollText } from "lucide-react";
import { useOverviewGet } from "@/api/generated/overview/overview";
import { cn } from "@/lib/utils";

interface NavItem {
    label: string;
    to: string;
}

// Design canvas «LeaseCore · админка арендаторов», доска ANav: only the sections the platform has; usage and
// updates join the group «Эксплуатация» later.
const billing: NavItem[] = [
    { label: "Тарифы", to: "/plans" },
    { label: "Функции", to: "/features" },
    { label: "Счета", to: "/invoices" },
];

const itemClass =
    "flex h-[34px] items-center gap-2.5 rounded-md px-2.5 text-[13.5px] font-medium outline-none hover:bg-sidebar-hover focus-visible:ring-[3px] focus-visible:ring-ring/50";
const activeClass = "bg-sidebar-active text-white hover:bg-sidebar-active";

const under = (pathname: string, to: string) => pathname === to || pathname.startsWith(`${to}/`);

function Logo() {
    return (
        <Link to="/" className="flex items-center gap-2.5 rounded-md px-1.5 py-1 text-white outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50">
            <svg width="28" height="28" viewBox="0 0 32 32" fill="none" aria-hidden>
                <rect x="0.5" y="0.5" width="31" height="31" rx="7.5" fill="#2a2c33" />
                <path d="M10 9v14h12" stroke="#fafafa" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
                <path d="M15 18l3-3 2 2 3-4" stroke="#f97316" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
            </svg>
            <span className="flex flex-col leading-tight">
                <span className="text-[15px] font-semibold">LeaseCore</span>
                <span className="text-[11px] font-medium tracking-wide text-orange-500">Платформа</span>
            </span>
        </Link>
    );
}

/** The dark sidebar of the platform's admin: the overview, the companies, billing, operations and the journal. */
export function Sidebar() {
    const pathname = useRouterState({ select: (s) => s.location.pathname });
    const overview = useOverviewGet();
    const attention = overview.data?.attention.length ?? 0;

    return (
        <nav aria-label="Разделы платформы" className="flex w-64 shrink-0 flex-col gap-4 overflow-y-auto bg-sidebar px-3 py-3 text-sidebar-foreground">
            <div className="flex h-10 items-center">
                <Logo />
            </div>
            <div className="flex flex-col gap-0.5">
                <Link to="/" className={cn(itemClass, pathname === "/" && activeClass)} aria-current={pathname === "/" ? "page" : undefined}>
                    <House className="size-4 shrink-0" aria-hidden />
                    Обзор
                </Link>
                <Link to="/tenants" className={cn(itemClass, under(pathname, "/tenants") && activeClass)} aria-current={under(pathname, "/tenants") ? "page" : undefined}>
                    <Building2 className="size-4 shrink-0" aria-hidden />
                    <span className="grow">Арендаторы</span>
                    {attention > 0 && (
                        <span title="Требуют внимания" className="flex h-[18px] min-w-[18px] items-center justify-center rounded-full bg-orange-600 px-1.5 text-[11px] font-semibold text-white">
                            {attention}
                        </span>
                    )}
                </Link>
                <div className={cn(itemClass, "hover:bg-transparent", billing.some((i) => under(pathname, i.to)) && "text-white")}>
                    <CreditCard className="size-4 shrink-0" aria-hidden />
                    Тарифы и биллинг
                </div>
                <div className="mt-0.5 mb-1.5 ml-[17px] flex flex-col gap-px border-l border-sidebar-border pl-2">
                    {billing.map((item) => {
                        const active = under(pathname, item.to);
                        return (
                            <Link
                                key={item.to}
                                to={item.to}
                                aria-current={active ? "page" : undefined}
                                className={cn(
                                    "flex h-[30px] items-center rounded-md px-2.5 text-[13.5px] text-sidebar-muted outline-none hover:bg-sidebar-hover hover:text-sidebar-foreground focus-visible:ring-[3px] focus-visible:ring-ring/50",
                                    active && "bg-sidebar-active font-semibold text-white hover:bg-sidebar-active hover:text-white",
                                )}
                            >
                                {item.label}
                            </Link>
                        );
                    })}
                </div>
                <div className="mx-2.5 my-2 h-px bg-sidebar-border" aria-hidden />
                <span className="px-2.5 pt-1 pb-1 text-[11px] font-medium tracking-wide text-sidebar-muted uppercase">Эксплуатация</span>
                <Link to="/clusters" className={cn(itemClass, under(pathname, "/clusters") && activeClass)} aria-current={under(pathname, "/clusters") ? "page" : undefined}>
                    <Database className="size-4 shrink-0" aria-hidden />
                    Кластеры баз
                </Link>
                <div className="mx-2.5 my-2 h-px bg-sidebar-border" aria-hidden />
                <Link to="/journal" className={cn(itemClass, under(pathname, "/journal") && activeClass)} aria-current={under(pathname, "/journal") ? "page" : undefined}>
                    <ScrollText className="size-4 shrink-0" aria-hidden />
                    Журнал
                </Link>
            </div>
        </nav>
    );
}
