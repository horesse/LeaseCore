import * as React from "react";
import { Link, useRouterState } from "@tanstack/react-router";
import { BookOpen, Briefcase, ChevronRight, Mail, Network, Package, ShieldCheck, Users } from "lucide-react";
import { cn } from "@/lib/utils";
import { Features, Roles, useSession, type Feature } from "@/lib/session";

interface NavItem {
    label: string;
    to: string;
    /** Shown only to this role (the page needs it). */
    needs?: string;
    /** ORG-8, ORG-10: the few sections a partner works in. */
    partner?: boolean;
    /** Active only on this very address, not on the pages under it. */
    exact?: boolean;
    /** Other pages the item stays highlighted on: one item for a section with tabs. */
    also?: string[];
    /** A paid function: without it in the plan only the administrators see the item, which leads to its offer (X7). */
    feature?: Feature;
}

interface NavGroup {
    id: string;
    title: string;
    Icon: typeof Briefcase;
    items: NavItem[];
    /** A section of one page: the group is the link itself, with nothing to fold. */
    single?: boolean;
}

// Design canvas «LeaseCore · новая навигация»: groups fold so the menu does not scroll; the group of the current
// page is always open. A section that is one page with its own panel (Структура) is a single item.
const navigation: NavGroup[] = [
    {
        id: "work",
        title: "Работа",
        Icon: Briefcase,
        items: [
            { label: "Сделки", to: "/deals", partner: true },
            { label: "Заявления", to: "/applications", partner: true },
            { label: "Договоры", to: "/contracts", partner: true },
            { label: "Платежи", to: "/payments" },
        ],
    },
    {
        id: "parties",
        title: "Лица",
        Icon: Users,
        items: [
            { label: "Все лица", to: "/parties", partner: true },
            { label: "Клиенты", to: "/clients" },
            { label: "Партнёры", to: "/partners" },
        ],
    },
    {
        id: "catalog",
        title: "Каталог",
        Icon: Package,
        items: [
            { label: "Продукты", to: "/catalog/products" },
            { label: "Имущество", to: "/catalog/asset-types", also: ["/catalog/characteristics"] },
            { label: "Шаблоны документов", to: "/catalog/templates", needs: Roles.ProductOwner },
        ],
    },
    {
        id: "reference",
        title: "НСИ",
        Icon: BookOpen,
        items: [
            { label: "Справочники", to: "/reference/dictionaries" },
            { label: "Курсы валют", to: "/reference/rates" },
            { label: "Индексы ставок", to: "/reference/indexes" },
            { label: "Производственный календарь", to: "/reference/calendar" },
        ],
    },
    {
        id: "structure",
        title: "Структура",
        Icon: Network,
        single: true,
        items: [{ label: "Структура", to: "/structure" }],
    },
    {
        id: "informing",
        title: "Информирование",
        Icon: Mail,
        items: [
            { label: "Подписки", to: "/informing", exact: true, also: ["/informing/subscriptions"], feature: Features.Informing },
            { label: "Шаблоны писем", to: "/informing/templates", feature: Features.Informing },
            { label: "Журнал писем", to: "/informing/letters", feature: Features.Informing },
            { label: "Настройки", to: "/informing/settings", feature: Features.Informing },
        ],
    },
    {
        id: "admin",
        title: "Администрирование",
        Icon: ShieldCheck,
        items: [
            { label: "Учётные записи", to: "/admin/accounts", needs: Roles.ReferenceAdmin },
            { label: "Доступ к подразделениям", to: "/admin/access-requests" },
            { label: "Журнал изменений", to: "/admin/audit" },
            { label: "Тариф и лимиты", to: "/admin/plan", needs: Roles.ReferenceAdmin },
        ],
    },
];

const storageKey = "leasecore.nav.open";

function isActive(item: NavItem, pathname: string) {
    const under = (path: string) => pathname === path || (!item.exact && pathname.startsWith(`${path}/`));
    const onPage = under(item.to) || (item.also ?? []).some((p) => pathname === p || pathname.startsWith(`${p}/`));
    return onPage;
}

/** Groups the user opened, remembered in the browser; «Работа» is open until the user folds it. */
function useOpenGroups(): [Set<string>, (id: string) => void] {
    const [open, setOpen] = React.useState<Set<string>>(() => {
        try {
            const saved = localStorage.getItem(storageKey);
            if (saved) return new Set(JSON.parse(saved) as string[]);
        } catch {
            // Blocked storage: the default below.
        }
        return new Set(["work"]);
    });
    const toggle = (id: string) =>
        setOpen((current) => {
            const next = new Set(current);
            if (!next.delete(id)) next.add(id);
            try {
                localStorage.setItem(storageKey, JSON.stringify([...next]));
            } catch {
                // The fold lasts until the page is reloaded.
            }
            return next;
        });
    return [open, toggle];
}

function Logo() {
    return (
        <Link to="/" className="flex items-center gap-2.5 rounded-md px-1.5 py-1 text-white outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50">
            <svg width="28" height="28" viewBox="0 0 32 32" fill="none" aria-hidden>
                <rect x="0.5" y="0.5" width="31" height="31" rx="7.5" fill="#2a2c33" />
                <path d="M10 9v14h12" stroke="#fafafa" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
                <path d="M15 18l3-3 2 2 3-4" stroke="#f97316" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
            </svg>
            <span className="text-[15px] font-semibold">LeaseCore</span>
        </Link>
    );
}

/** The dark sidebar: sections only; search, notifications and the user live in the header. */
export function Sidebar() {
    const { isStaff, isPartner, has, hasFeature, isAdmin } = useSession();
    const pathname = useRouterState({ select: (s) => s.location.pathname });
    const [open, toggle] = useOpenGroups();

    const groups = navigation
        .map((group) => ({
            ...group,
            items: group.items.filter(
                (i) => (isStaff || (isPartner && i.partner)) && (!i.needs || has(i.needs)) && (!i.feature || hasFeature(i.feature) || isAdmin),
            ),
        }))
        .filter((group) => group.items.length > 0);

    return (
        <nav aria-label="Разделы" className="flex w-64 shrink-0 flex-col gap-4 overflow-y-auto bg-sidebar px-3 py-3 text-sidebar-foreground">
            <div className="flex h-8 items-center">
                <Logo />
            </div>
            <div className="flex flex-col gap-0.5">
                {groups.map((group) => {
                    const current = group.items.some((i) => isActive(i, pathname));
                    const expanded = current || open.has(group.id);
                    const listId = `nav-${group.id}`;
                    if (group.single) {
                        const item = group.items[0];
                        return (
                            <Link
                                key={group.id}
                                to={item.to}
                                search={{}}
                                aria-current={current ? "page" : undefined}
                                className={cn(
                                    "flex h-[34px] w-full items-center gap-2.5 rounded-md px-2.5 text-[13.5px] font-medium outline-none hover:bg-sidebar-hover focus-visible:ring-[3px] focus-visible:ring-ring/50",
                                    current && "bg-sidebar-active text-white hover:bg-sidebar-active",
                                )}
                            >
                                <group.Icon className="size-4 shrink-0" aria-hidden />
                                {group.title}
                            </Link>
                        );
                    }
                    return (
                        <div key={group.id} className="flex flex-col">
                            <button
                                type="button"
                                aria-expanded={expanded}
                                aria-controls={listId}
                                onClick={() => !current && toggle(group.id)}
                                className={cn(
                                    "flex h-[34px] w-full items-center gap-2.5 rounded-md px-2.5 text-left text-[13.5px] font-medium outline-none hover:bg-sidebar-hover focus-visible:ring-[3px] focus-visible:ring-ring/50",
                                    current && "text-white",
                                )}
                            >
                                <group.Icon className="size-4 shrink-0" aria-hidden />
                                <span className="grow">{group.title}</span>
                                <ChevronRight className={cn("size-3.5 text-sidebar-muted transition-transform", expanded && "rotate-90")} aria-hidden />
                            </button>
                            {expanded && (
                                <div id={listId} className="mt-0.5 mb-1.5 ml-[17px] flex flex-col gap-px border-l border-sidebar-border pl-2">
                                    {group.items.map((item) => {
                                        const active = isActive(item, pathname);
                                        return (
                                            <Link
                                                key={item.label}
                                                to={item.to}
                                                search={{}}
                                                aria-current={active ? "page" : undefined}
                                                activeOptions={{ includeSearch: false }}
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
                            )}
                        </div>
                    );
                })}
            </div>
        </nav>
    );
}
