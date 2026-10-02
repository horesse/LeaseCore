import { Link, Navigate, Outlet, useRouterState } from "@tanstack/react-router";
import { useAuth } from "react-oidc-context";
import { ChevronsUpDown, LogOut } from "lucide-react";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Roles, useSession } from "@/lib/session";
import { NotificationBell } from "@/features/notifications/notification-bell";
import { GlobalSearch } from "./global-search";

interface NavItem {
    label: string;
    to: string;
    /** Shown only to this role (the page needs it). */
    role?: string;
    /** ORG-8, ORG-10: the few sections a partner works in. */
    partner?: boolean;
    /** Other pages the item stays highlighted on: one item for a section with tabs. */
    also?: string[];
}

// Work sections (contracts, payments) appear with their days; what a role cannot use is not shown.
const navigation: { title: string; items: NavItem[] }[] = [
    {
        title: "Работа",
        items: [
            { label: "Сделки", to: "/deals", partner: true },
            { label: "Заявления", to: "/applications", partner: true },
            { label: "Договоры", to: "/contracts", partner: true },
            { label: "Платежи", to: "/payments" },
        ],
    },
    { title: "Данные", items: [{ label: "Лица", to: "/parties", partner: true }] },
    {
        title: "Каталог",
        items: [
            { label: "Продукты", to: "/catalog/products" },
            { label: "Имущество", to: "/catalog/asset-types", also: ["/catalog/characteristics"] },
            { label: "Шаблоны документов", to: "/catalog/templates", role: Roles.ProductOwner },
        ],
    },
    {
        title: "НСИ",
        items: [
            { label: "Справочники", to: "/reference/dictionaries" },
            { label: "Курсы валют", to: "/reference/rates" },
            { label: "Индексы ставок", to: "/reference/indexes" },
            { label: "Производственный календарь", to: "/reference/calendar" },
        ],
    },
    {
        title: "Администрирование",
        items: [
            { label: "Оргструктура", to: "/admin/org-units" },
            { label: "Сотрудники", to: "/admin/employees" },
            { label: "Доступ к подразделениям", to: "/admin/access-requests" },
            { label: "Журнал изменений", to: "/admin/audit" },
            { label: "Информирование", to: "/informing", also: ["/informing/"] },
        ],
    },
];

function Logo() {
    return (
        <div className="flex items-center gap-2.5 px-2 py-1">
            <svg width="28" height="28" viewBox="0 0 32 32" fill="none" aria-hidden>
                <rect x="0.5" y="0.5" width="31" height="31" rx="7.5" fill="#18181b" />
                <path d="M10 9v14h12" stroke="#fafafa" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
                <path d="M15 18l3-3 2 2 3-4" stroke="#f97316" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
            </svg>
            <span className="text-[15px] font-semibold">LeaseCore</span>
        </div>
    );
}

/** «00123 – Петрова И. А.»; the whole block opens the user menu, «Выйти» is its last, separated item. */
function UserMenu() {
    const auth = useAuth();
    const { employee, me, isLoading } = useSession();
    const profile = auth.user?.profile;
    const fallbackName = [profile?.family_name, profile?.given_name].filter(Boolean).join(" ") || me?.userName || "";

    if (isLoading) return <Skeleton className="h-11 w-full" />;

    return (
        <DropdownMenu>
            <DropdownMenuTrigger
                data-testid="user-menu"
                className="flex w-full items-center gap-2 rounded-md p-2 text-left outline-none hover:bg-zinc-100 focus-visible:ring-[3px] focus-visible:ring-ring/50 data-[state=open]:bg-zinc-100"
            >
                <span className="flex min-w-0 grow flex-col gap-0.5">
                    <span className="truncate text-[13px] font-medium" title={employee?.fullName ?? fallbackName}>
                        {employee ? (
                            <>
                                <span className="font-mono text-xs text-muted-foreground">{employee.personnelNumber}</span> – {employee.shortName}
                            </>
                        ) : (
                            fallbackName
                        )}
                    </span>
                    <span className="truncate text-xs text-muted-foreground">
                        {employee ? `${employee.position} · ${employee.unitName}` : "Внешний пользователь"}
                    </span>
                </span>
                <ChevronsUpDown className="size-4 shrink-0 text-muted-foreground" aria-hidden />
            </DropdownMenuTrigger>
            <DropdownMenuContent side="top" align="start" className="w-[216px]">
                <DropdownMenuLabel className="flex flex-col gap-0.5">
                    <span className="font-medium">{employee?.fullName ?? fallbackName}</span>
                    <span className="text-xs font-normal text-muted-foreground">{profile?.email ?? me?.userName}</span>
                </DropdownMenuLabel>
                <DropdownMenuSeparator />
                <DropdownMenuItem onSelect={() => void auth.signoutRedirect()}>
                    <LogOut aria-hidden />
                    Выйти
                </DropdownMenuItem>
            </DropdownMenuContent>
        </DropdownMenu>
    );
}

export function AppShell() {
    const { isStaff, isPartner, has, isLoading, error } = useSession();
    const pathname = useRouterState({ select: (s) => s.location.pathname });
    const sections = navigation
        .map((group) => ({ ...group, items: group.items.filter((i) => (isStaff || (isPartner && i.partner)) && (!i.role || has(i.role))) }))
        .filter((group) => group.items.length > 0);

    return (
        <div className="flex h-full">
            <nav aria-label="Разделы" className="flex w-60 shrink-0 flex-col gap-5 border-r bg-sidebar px-3 py-4">
                <div className="flex items-center justify-between">
                    <Logo />
                    {isStaff && <NotificationBell />}
                </div>
                {(isStaff || isPartner) && <GlobalSearch />}
                {sections.map((group) => (
                        <div key={group.title} className="flex flex-col gap-0.5">
                            <div className="px-2 pb-1.5 text-xs font-medium text-muted-foreground">{group.title}</div>
                            {group.items.map((item) => (
                                <Link
                                    key={item.to}
                                    to={item.to}
                                    data-also={item.also?.some((p) => pathname.startsWith(p)) ? "active" : undefined}
                                    className="block rounded-md px-2 py-1.5 text-sm text-zinc-700 hover:bg-zinc-100 data-[status=active]:bg-zinc-200 data-[status=active]:font-medium data-[status=active]:text-foreground data-[also=active]:bg-zinc-200 data-[also=active]:font-medium data-[also=active]:text-foreground"
                                >
                                    {item.label}
                                </Link>
                            ))}
                        </div>
                    ))}
                <div className="mt-auto border-t pt-2">
                    <UserMenu />
                </div>
            </nav>
            <main className="flex min-w-0 grow flex-col overflow-auto">
                {error ? (
                    <div className="p-6">
                        <ErrorBanner error={error} />
                    </div>
                ) : isLoading ? null : isStaff || isPartner ? (
                    <Outlet />
                ) : (
                    <NoAccess />
                )}
            </main>
        </div>
    );
}

function NoAccess() {
    return (
        <div className="flex grow items-center justify-center p-6 text-center">
            <div className="flex max-w-md flex-col gap-2">
                <h1 className="text-lg font-semibold">Нет доступа к разделам LeaseCore</h1>
                <p className="text-sm text-muted-foreground">У вашей учётной записи нет роли сотрудника или партнёра. Если вам нужен доступ, обратитесь к администратору.</p>
            </div>
        </div>
    );
}

export function NotFound() {
    return (
        <div className="flex grow items-center justify-center p-6 text-center">
            <div className="flex flex-col gap-2">
                <h1 className="text-lg font-semibold">Страница не найдена</h1>
                <p className="text-sm text-muted-foreground">Её нет или она вам недоступна.</p>
                <Link to="/" className="text-sm underline">
                    На главную
                </Link>
            </div>
        </div>
    );
}


/** The start page: partners work with applications, staff start from the catalog. */
export function Home() {
    const { isPartner, isLoading } = useSession();
    if (isLoading) return null;
    return <Navigate to={isPartner ? "/applications" : "/catalog/asset-types"} replace />;
}
