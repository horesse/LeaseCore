import { Link } from "@tanstack/react-router";
import { useAuth } from "react-oidc-context";
import { ChevronDown, LogOut, Monitor, Moon, Plus, Sun } from "lucide-react";
import {
    DropdownMenu,
    DropdownMenuContent,
    DropdownMenuItem,
    DropdownMenuLabel,
    DropdownMenuRadioGroup,
    DropdownMenuRadioItem,
    DropdownMenuSeparator,
    DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { useSession } from "@/lib/session";
import { useTheme, type ThemeChoice } from "@/lib/theme";
import { NotificationBell } from "@/features/notifications/notification-bell";
import { GlobalSearch } from "./global-search";

const themes: { value: ThemeChoice; label: string; Icon: typeof Sun }[] = [
    { value: "light", label: "Светлая", Icon: Sun },
    { value: "dark", label: "Тёмная", Icon: Moon },
    { value: "system", label: "Как в системе", Icon: Monitor },
];

const triggerClass =
    "flex items-center gap-1.5 rounded-lg outline-none hover:bg-accent focus-visible:ring-[3px] focus-visible:ring-ring/50 data-[state=open]:bg-accent";

/** «+ Создать»: the records people start most often, whatever page they are on. */
function CreateMenu() {
    const { isStaff, readOnly } = useSession();
    // X3: a suspended company reads only, so there is nothing to create.
    if (readOnly) {
        return (
            <span title="Только просмотр" className="flex h-9 cursor-not-allowed items-center gap-1.5 rounded-lg border bg-card px-3 text-[13px] font-medium text-muted-foreground opacity-60">
                <Plus className="size-4" aria-hidden />
                Создать
                <span className="sr-only">: только просмотр</span>
            </span>
        );
    }

    return (
        <DropdownMenu>
            <DropdownMenuTrigger aria-label="Создать новое" className={`${triggerClass} h-9 border bg-card px-3 text-[13px] font-medium`}>
                <Plus className="size-4" aria-hidden />
                Создать
                <ChevronDown className="size-3.5 text-muted-foreground" aria-hidden />
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end">
                <DropdownMenuItem asChild>
                    <Link to="/applications/new">Заявление</Link>
                </DropdownMenuItem>
                {isStaff && (
                    <>
                        <DropdownMenuItem asChild>
                            <Link to="/clients/new">Клиент</Link>
                        </DropdownMenuItem>
                        <DropdownMenuItem asChild>
                            <Link to="/parties/new">Лицо</Link>
                        </DropdownMenuItem>
                    </>
                )}
            </DropdownMenuContent>
        </DropdownMenu>
    );
}

function initials(name: string) {
    return name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]?.toUpperCase())
        .join("");
}

/** The signed-in user: «табельный – ФИО» and the position; the menu holds the theme and «Выйти» as its last, separated item. */
function UserMenu() {
    const auth = useAuth();
    const { employee, me, isLoading } = useSession();
    const [theme, setTheme] = useTheme();
    const profile = auth.user?.profile;
    const fallbackName = [profile?.family_name, profile?.given_name].filter(Boolean).join(" ") || me?.userName || "";
    const name = employee?.shortName ?? fallbackName;

    if (isLoading) return <Skeleton className="h-10 w-44" />;

    return (
        <DropdownMenu>
            <DropdownMenuTrigger data-testid="user-menu" className={`${triggerClass} h-11 gap-2.5 py-1 pr-2 pl-1 text-left`}>
                <span aria-hidden className="flex size-8 shrink-0 items-center justify-center rounded-full bg-zinc-900 text-xs font-semibold text-zinc-50">
                    {initials(employee?.fullName ?? fallbackName)}
                </span>
                <span className="flex max-w-56 min-w-0 flex-col">
                    <span className="truncate text-[13px] font-medium" title={employee?.fullName ?? fallbackName}>
                        {employee ? (
                            <>
                                <span className="font-mono text-xs text-muted-foreground">{employee.personnelNumber}</span> – {name}
                            </>
                        ) : (
                            name
                        )}
                    </span>
                    <span className="truncate text-xs text-muted-foreground">{employee ? `${employee.position} · ${employee.unitName}` : "Внешний пользователь"}</span>
                </span>
                <ChevronDown className="size-3.5 shrink-0 text-muted-foreground" aria-hidden />
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="w-[280px]">
                <DropdownMenuLabel className="flex flex-col gap-0.5">
                    <span className="font-medium">{employee?.fullName ?? fallbackName}</span>
                    <span className="text-xs font-normal text-muted-foreground">{profile?.email ?? me?.userName}</span>
                </DropdownMenuLabel>
                <DropdownMenuSeparator />
                <DropdownMenuLabel className="pb-1 text-xs font-medium text-muted-foreground">Тема</DropdownMenuLabel>
                <DropdownMenuRadioGroup value={theme} onValueChange={(v) => setTheme(v as ThemeChoice)}>
                    {themes.map(({ value, label, Icon }) => (
                        <DropdownMenuRadioItem key={value} value={value} onSelect={(e) => e.preventDefault()}>
                            <Icon aria-hidden />
                            {label}
                        </DropdownMenuRadioItem>
                    ))}
                </DropdownMenuRadioGroup>
                <DropdownMenuSeparator />
                <DropdownMenuItem onSelect={() => void auth.signoutRedirect()}>
                    <LogOut aria-hidden />
                    Выйти
                </DropdownMenuItem>
            </DropdownMenuContent>
        </DropdownMenu>
    );
}

/** The header over every page: search, «Создать», notifications and the user. */
export function Topbar() {
    const { isStaff, isPartner } = useSession();
    const works = isStaff || isPartner;
    return (
        <header className="flex h-14 shrink-0 items-center gap-3 border-b bg-card pr-5 pl-8">
            {works && <GlobalSearch />}
            <span className="grow" />
            {works && <CreateMenu />}
            {isStaff && <NotificationBell />}
            <span className="mx-1 h-6 w-px bg-border" aria-hidden />
            <UserMenu />
        </header>
    );
}
