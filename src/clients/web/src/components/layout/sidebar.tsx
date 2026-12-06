import { Layout, Menu, type MenuProps } from "antd";
import { Link, useRouterState } from "@tanstack/react-router";
import { BookOpen, Boxes, Briefcase, CreditCard, FileStack, FileText, FolderOpen, House, Mail, Network, Package, ShieldCheck, Users } from "lucide-react";
import { appVersion } from "@/lib/config";
import { Permissions, useSession, type Permission } from "@/lib/session";

interface NavItem {
    label: string;
    to: string;
    /** Shown only to this role (the page needs it). */
    needs?: Permission;
    /** ORG-8, ORG-10: the few sections a partner works in. */
    partner?: boolean;
    /** Active only on this very address, not on the pages under it. */
    exact?: boolean;
    /** Other pages the item stays highlighted on: one item for a section with tabs. */
    also?: string[];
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
    { id: "home", title: "Главная", Icon: House, single: true, items: [{ label: "Главная", to: "/", exact: true }] },
    {
        id: "work",
        title: "Работа",
        Icon: Briefcase,
        items: [
            { label: "Сделки", to: "/deals", partner: true },
            { label: "Заявления", to: "/applications", partner: true },
            { label: "Кредитный комитет", to: "/credit", needs: Permissions.ApplicationRead },
            { label: "Договоры", to: "/contracts", partner: true },
            { label: "Платежи", to: "/payments", exact: true },
            { label: "Просрочка", to: "/payments/overdue", needs: Permissions.PaymentRead },
            { label: "Портфель", to: "/payments/portfolio", needs: Permissions.PaymentRead },
        ],
    },
    { id: "leasing-assets", title: "Объекты лизинга", Icon: Package, single: true,
        items: [{ label: "Объекты лизинга", to: "/leasing-assets", needs: Permissions.ContractRead }] },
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
            { label: "Шаблоны документов", to: "/catalog/templates", needs: Permissions.ProductWrite },
        ],
    },
    {
        id: "reference",
        title: "НСИ",
        Icon: BookOpen,
        // Design NsiSide: the section has its own panel of pages, so the menu holds one item.
        single: true,
        items: [{ label: "НСИ", to: "/reference" }],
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
            { label: "Обзор", to: "/informing", exact: true },
            { label: "Подписки", to: "/informing/subscriptions" },
            { label: "Шаблоны писем", to: "/informing/templates" },
            { label: "Журнал писем", to: "/informing/letters" },
            { label: "Настройки", to: "/informing/settings" },
        ],
    },
    {
        id: "admin",
        title: "Администрирование",
        Icon: ShieldCheck,
        // Design AdmSide: the section has its own panel of pages, so the menu holds one item.
        single: true,
        items: [{ label: "Администрирование", to: "/admin" }],
    },
];

function isActive(item: NavItem, pathname: string) {
    return pathname === item.to || (!item.exact && pathname.startsWith(`${item.to}/`)) ||
        (item.also ?? []).some((path) => pathname === path || pathname.startsWith(`${path}/`));
}

const icons: Record<string, typeof Briefcase> = {
    "/deals": Briefcase, "/applications": FileText, "/contracts": FileStack, "/payments": CreditCard,
    "/parties": Users, "/clients": Users, "/partners": Users,
    "/catalog/products": Package, "/catalog/asset-types": Boxes, "/catalog/templates": FolderOpen,
};

export function Sidebar() {
    const { isStaff, isPartner, has, error, isLoading } = useSession();
    const pathname = useRouterState({ select: (state) => state.location.pathname });
    const groups = navigation.map((group) => ({
        ...group,
        items: group.items.filter((item) => (isStaff || (isPartner && item.partner)) && (!item.needs || has(item.needs))),
    })).filter((group) => group.items.length > 0);
    const active = groups.flatMap((group) => group.items).find((item) => isActive(item, pathname))?.to;
    const items: MenuProps["items"] = groups.flatMap<NonNullable<MenuProps["items"]>[number]>((group) => {
        const links = group.items.map((item) => {
            const Icon = icons[item.to] ?? group.Icon;
            return {
                key: item.to,
                icon: <Icon size={16} aria-hidden />,
                label: <Link to={item.to} search={{}} aria-current={active === item.to ? "page" : undefined}
                    className="block truncate">{item.label}</Link>,
            };
        });
        return group.single ? links : [{ key: group.id, type: "group" as const, label: group.title, children: links }];
    });

    return (
        <Layout.Sider width={232} className="aegis-sidebar border-r">
            <nav id="app-navigation" aria-label="Разделы" className="min-h-0 flex-1 overflow-y-auto py-2">
                <Menu items={items} selectedKeys={active ? [active] : []} mode="inline" inlineIndent={16} />
            </nav>
            <footer className="grid gap-1.5 border-t px-4 py-3 text-xs text-muted-foreground">
                <span>Версия <span className="mono">{appVersion}</span></span>
                <span className="flex items-center gap-2">
                    <span className={`size-2 ${error ? "bg-red-600" : isLoading ? "bg-amber-600" : "bg-green-600"}`} aria-hidden />
                    {error ? "API недоступен" : isLoading ? "Подключение к API" : "API подключён"}
                </span>
            </footer>
        </Layout.Sider>
    );
}
