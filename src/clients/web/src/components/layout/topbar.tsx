import type { useSeasonalAppearance, WinterChoice } from "@/lib/seasonal-appearance";
import { Avatar, Button, Dropdown, Layout, Popover, Tag, type MenuProps } from "antd";
import { Link } from "@tanstack/react-router";
import { useAuth } from "react-oidc-context";
import { Building2, Check, ChevronDown, CircleHelp, Grid3X3, LogOut, Plus, Shield, Snowflake } from "lucide-react";
import { Skeleton } from "@/components/ui/skeleton";
import { useSession } from "@/lib/session";
import { useOrgUnits } from "@/features/structure/queries";
import { NotificationBell } from "@/features/notifications/notification-bell";
import { GlobalSearch } from "./global-search";
import { appVersion } from "@/lib/config";

const headerButton = "aegis-header-button";

function CreateMenu({ isStaff }: { isStaff: boolean }) {
    const items: MenuProps["items"] = [
        { key: "application", label: <Link to="/applications/new">Заявление</Link> },
        ...(isStaff ? [
            { key: "client", label: <Link to="/clients/new">Клиент</Link> },
            { key: "party", label: <Link to="/parties/new">Лицо</Link> },
        ] : []),
    ];
    return (
        <Dropdown menu={{ items }} trigger={["click"]}>
            <Button className={headerButton} type="text" icon={<Plus size={16} />} aria-label="Создать новое">
                Создать <ChevronDown size={14} aria-hidden />
            </Button>
        </Dropdown>
    );
}

const winterChoices: { key: WinterChoice; label: string }[] = [
    { key: "auto", label: "Автоматически · 25 декабря — 7 января" },
    { key: "on", label: "Включить" },
    { key: "off", label: "Выключить" },
];

function UserMenu({ winter }: { winter: ReturnType<typeof useSeasonalAppearance> }) {
    const auth = useAuth();
    const { employee, me, isLoading } = useSession();
    const profile = auth.user?.profile;
    const fallbackName = [profile?.family_name, profile?.given_name].filter(Boolean).join(" ") || me?.userName || "";
    const fullName = employee?.fullName ?? fallbackName;
    const initials = fullName.trim().split(/\s+/).slice(0, 2).map((part) => part[0]?.toUpperCase()).join("");

    if (isLoading) return <Skeleton className="h-7 w-28" />;

    const items: MenuProps["items"] = [
        { key: "profile", type: "group", label: (
            <div className="flex flex-col gap-0.5">
                <strong className="text-sm text-foreground">{fullName}</strong>
                <span>{employee?.position || profile?.email || me?.userName}</span>
            </div>
        ) },
        { type: "divider" },
        {
            key: "winter", type: "group", label: "Новогоднее оформление",
            children: winterChoices.map(({ key, label }) => ({
                key, label, onClick: () => winter.setChoice(key),
                icon: winter.choice === key ? <Check size={16} aria-label="Выбрано" /> : <span className="inline-block size-4" aria-hidden />,
            })),
        },
        { type: "divider" },
        { key: "security", icon: <Shield size={16} />, label: <Link to="/account/security" search={{}}>Безопасность учётной записи</Link> },
        { key: "privacy", label: <a href="/privacy.html" target="_blank" rel="noopener noreferrer">Политика конфиденциальности</a> },
        { key: "version", type: "group", label: `LeaseCore ${appVersion}` },
        { type: "divider" },
        { key: "logout", icon: <LogOut size={16} />, label: "Выйти", onClick: () => void auth.signoutRedirect() },
    ];

    return (
        <Dropdown menu={{ items }} trigger={["click"]} placement="bottomRight">
            <Button className={headerButton} type="text" data-testid="user-menu" aria-label="Профиль">
                <Avatar shape="square" size={28} className="aegis-avatar">{initials || "—"}</Avatar>
                <span className="max-w-40 truncate">{employee?.shortName ?? fallbackName}</span>
                <ChevronDown size={14} aria-hidden />
            </Button>
        </Dropdown>
    );
}

function UnitMenu() {
    const { employee } = useSession();
    const units = useOrgUnits();
    const items = (units.data ?? []).map((unit) => ({
        key: String(unit.id),
        label: <Link to="/structure" search={{ unit: unit.id }}>{unit.name}</Link>,
    }));
    return (
        <Dropdown menu={{ items, selectedKeys: items.filter((_, index) => units.data?.[index].name === employee?.unitName).map((item) => item.key), style: { maxHeight: 360, overflow: "auto" } }}
            trigger={["click"]} placement="bottomRight">
            <Button className={headerButton} type="text" icon={<Building2 size={16} />} aria-label="Подразделения">
                <span className="max-w-36 truncate">{employee?.unitName ?? "Подразделения"}</span>
                <ChevronDown size={14} aria-hidden />
            </Button>
        </Dropdown>
    );
}

export function Topbar({ menuOpen, onToggleMenu, winter }: { menuOpen: boolean; onToggleMenu: () => void; winter: ReturnType<typeof useSeasonalAppearance> }) {
    const { isStaff, isPartner } = useSession();
    const works = isStaff || isPartner;
    const local = /^(localhost|127\.0\.0\.1)$|\.localhost$/.test(window.location.hostname);
    return (
        <Layout.Header className="aegis-header flex shrink-0 items-center">
            <Button className={`${headerButton} w-12`} type="text" aria-label="Разделы" aria-controls="app-navigation"
                aria-expanded={menuOpen} icon={<Grid3X3 size={18} />} onClick={onToggleMenu} />
            <Link to="/" className="aegis-brand flex shrink-0 items-center gap-2 pl-1 pr-3 text-white hover:text-white">
                {winter.active ? <Snowflake size={17} aria-label="Новогоднее оформление включено" /> : <Shield size={17} aria-hidden />}
                <span className="font-semibold">LeaseCore</span>
                <span className="text-[13px] text-[#8A93A0]">Лизинговые операции</span>
            </Link>
            {(import.meta.env.DEV || local) && <Tag className="aegis-environment">ТЕСТ</Tag>}
            <div className="flex min-w-0 flex-1 justify-center px-4">{works && <GlobalSearch />}</div>
            <div className="flex shrink-0 items-center">
                {works && <CreateMenu isStaff={isStaff} />}
                {isStaff && <UnitMenu />}
                <Popover trigger="click" placement="bottomRight" title="Справка" content={<p>Глобальный поиск <kbd className="mono ml-2 border bg-background px-1">Ctrl K</kbd></p>}>
                    <Button className={headerButton} type="text" aria-label="Справка" icon={<CircleHelp size={17} />} />
                </Popover>
                {isStaff && <NotificationBell />}
                <UserMenu winter={winter} />
            </div>
        </Layout.Header>
    );
}
