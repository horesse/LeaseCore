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
import { roleNames, useSession } from "@/lib/session";
import { useTheme, type ThemeChoice } from "@/lib/theme";
import { TenantSearch } from "./tenant-search";

const themes: { value: ThemeChoice; label: string; Icon: typeof Sun }[] = [
    { value: "light", label: "Светлая", Icon: Sun },
    { value: "dark", label: "Тёмная", Icon: Moon },
    { value: "system", label: "Как в системе", Icon: Monitor },
];

const triggerClass =
    "flex items-center gap-1.5 rounded-lg outline-none hover:bg-accent focus-visible:ring-[3px] focus-visible:ring-ring/50 data-[state=open]:bg-accent";

function initials(name: string) {
    return name
        .split(/[\s.]+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]?.toUpperCase())
        .join("");
}

/** The administrator of the platform, their roles, the theme and «Выйти». */
function UserMenu() {
    const auth = useAuth();
    const { me, isLoading } = useSession();
    const [theme, setTheme] = useTheme();
    const name = me?.name ?? me?.userName ?? auth.user?.profile.preferred_username ?? "";
    const roles = (me?.roles ?? []).map((r) => roleNames[r] ?? r);

    if (isLoading) return <Skeleton className="h-10 w-44" />;

    return (
        <DropdownMenu>
            <DropdownMenuTrigger data-testid="user-menu" className={`${triggerClass} h-11 gap-2.5 py-1 pr-2 pl-1 text-left`}>
                <span aria-hidden className="flex size-8 shrink-0 items-center justify-center rounded-full bg-zinc-900 text-xs font-semibold text-zinc-50">
                    {initials(name)}
                </span>
                <span className="flex max-w-56 min-w-0 flex-col">
                    <span className="truncate text-[13px] font-medium">{name}</span>
                    <span className="truncate text-xs text-muted-foreground">{roles.join(", ") || "Нет роли"}</span>
                </span>
                <ChevronDown className="size-3.5 shrink-0 text-muted-foreground" aria-hidden />
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="w-[280px]">
                <DropdownMenuLabel className="flex flex-col gap-0.5">
                    <span className="font-medium">{name}</span>
                    <span className="text-xs font-normal text-muted-foreground">{me?.email ?? me?.userName}</span>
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

/** The header: the search of companies, «Арендатор» for those who create them, and the user. */
export function Topbar() {
    const { manageTenants } = useSession();
    return (
        <header className="flex h-14 shrink-0 items-center gap-3 border-b bg-card pr-5 pl-8">
            <TenantSearch />
            <span className="grow" />
            {manageTenants && (
                <Link
                    to="/tenants/new"
                    className={`${triggerClass} h-9 border bg-card px-3 text-[13px] font-medium`}
                >
                    <Plus className="size-4" aria-hidden />
                    Арендатор
                </Link>
            )}
            <span className="mx-1 h-6 w-px bg-border" aria-hidden />
            <UserMenu />
        </header>
    );
}
