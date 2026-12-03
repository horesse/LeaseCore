import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { Box, PageBody, PageHeader, UnderlineTabs } from "@/components/common/page-header";
import { SearchInput } from "@/components/common/search-input";
import { useProducts } from "@/features/products/api";
import { Badge } from "@/components/common/detail-ui";
import { Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { useSubscriptionList } from "@/api/generated/informing/informing";
import type { DeliveryMode, EventDto, InformingEvent, SubscriptionRow } from "@/api/generated/model";
import { modeLabels, plural, useCatalog, useSubscriptionMutations } from "./api";
import { SubscriptionModal } from "./subscription-modal";

export interface SubscriptionsSearch {
    state?: "on" | "off";
    event?: InformingEvent;
    mode?: DeliveryMode;
    product?: number;
    q?: string;
}

export function useCanManageInforming() {
    const { has } = useSession();
    return has(Permissions.InformingWrite);
}

/** Design I1 «Когда»: «сразу», «за 3 раб. дня», «через 7 дней, 3 раза». */
function when(r: SubscriptionRow, definition: EventDto | undefined): string {
    if (!definition || definition.timing === "Instant") return "сразу";
    const n = Math.abs(r.offsetDays);
    const unit = r.workingDaysOnly ? "раб. " + plural(n, "день", "дня", "дней") : plural(n, "день", "дня", "дней");
    let text = r.offsetDays === 0 ? `в день ${definition.dateLabel}` : r.offsetDays < 0 ? `за ${n} ${unit}` : `через ${n} ${unit}`;
    if (r.repeatEveryDays && r.repeatTimes) text += `, ещё ${r.repeatTimes} ${plural(r.repeatTimes, "раз", "раза", "раз")}`;
    return text;
}

function products(r: SubscriptionRow, names: Map<number, string>): string {
    if (r.productIds.length === 0) return r.excludedProductIds.length > 0 ? `все, кроме ${r.excludedProductIds.length}` : "все";
    if (r.productIds.length === 1) return names.get(r.productIds[0]) ?? "1 продукт";
    return `${r.productIds.length} ${plural(r.productIds.length, "продукт", "продукта", "продуктов")}`;
}

function EnabledSwitch({ row, disabled }: { row: SubscriptionRow; disabled: boolean }) {
    const { setEnabled } = useSubscriptionMutations();
    return (
        <Switch
            checked={row.enabled}
            disabled={disabled || setEnabled.isPending}
            aria-label={`Подписка «${row.name}» включена`}
            onCheckedChange={(enabled) =>
                setEnabled.mutate({ id: row.id, data: { enabled } }, { onSuccess: () => toast.success(`«${row.name}» ${enabled ? "включена" : "выключена"}`), onError: (e) => toast.error(e.message) })
            }
        />
    );
}

/**
 * Design I1 «Подписки»: the subscriptions to the events of a contract, enabled or not, with a switch in each row and the
 * filters of the canvas. A subscription opens in the modal I2 over the list; its address is the subscription's.
 */
export function SubscriptionsPage({ open }: { open?: { id?: number; productId?: number } }) {
    const search = useSearch({ strict: false }) as SubscriptionsSearch;
    const navigate = useNavigate();
    const subscriptions = useSubscriptionList();
    const catalog = useCatalog();
    const productList = useProducts();
    const canManage = useCanManageInforming();
    const definitions = new Map((catalog.data?.events ?? []).map((e) => [e.event, e]));
    const productNames = new Map((productList.data ?? []).map((p) => [p.id, p.name]));
    const all = subscriptions.data ?? [];
    const go = (patch: Partial<SubscriptionsSearch>) => void navigate({ to: "/informing/subscriptions", search: { ...search, ...patch } });
    const q = search.q?.trim().toLowerCase() ?? "";
    const filtered = all.filter(
        (s) =>
            (!q || s.name.toLowerCase().includes(q) || (s.templateName ?? "").toLowerCase().includes(q)) &&
            (!search.event || s.event === search.event) &&
            (!search.mode || s.mode === search.mode) &&
            (!search.product || (s.productIds.length === 0 ? !s.excludedProductIds.includes(search.product) : s.productIds.includes(search.product))),
    );
    const rows = filtered.filter((s) => !search.state || s.enabled === (search.state === "on"));
    const close = () => void navigate({ to: "/informing/subscriptions", search });

    return (
        <PageBody>
            <PageHeader
                crumbs={[{ label: "Информирование", to: "/informing" }, { label: "Подписки" }]}
                title="Подписки"
                actions={
                    canManage && (
                        <Button asChild>
                            <Link to="/informing/subscriptions/new" search={search}>
                                Новая подписка
                            </Link>
                        </Button>
                    )
                }
            />
            <UnderlineTabs
                label="Состояние"
                current={search.state ?? "all"}
                onSelect={(k) => go({ state: k === "all" ? undefined : k })}
                items={[
                    { key: "all", label: "Все", count: filtered.length },
                    { key: "on", label: "Включены", count: filtered.filter((s) => s.enabled).length },
                    { key: "off", label: "Выключены", count: filtered.filter((s) => !s.enabled).length },
                ]}
            />
            <div className="flex flex-wrap items-center gap-2">
                <SearchInput aria-label="Поиск подписки" placeholder="Название подписки" className="w-[340px]" defaultValue={search.q ?? ""} onChange={(e) => go({ q: e.target.value || undefined })} />
                <FilterChip label="Событие" value={search.event ? (definitions.get(search.event)?.name ?? search.event) : null} onClear={() => go({ event: undefined })}>
                    {(done) =>
                        (catalog.data?.events ?? []).map((e) => (
                            <FilterOption key={e.event} selected={search.event === e.event} onSelect={() => (go({ event: e.event }), done())}>
                                {e.name}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
                <FilterChip label="Режим" value={search.mode ? modeLabels[search.mode] : null} onClear={() => go({ mode: undefined })}>
                    {(done) =>
                        (["Urgent", "Batch"] as DeliveryMode[]).map((m) => (
                            <FilterOption key={m} selected={search.mode === m} onSelect={() => (go({ mode: m }), done())}>
                                {modeLabels[m]}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
                <FilterChip label="Продукт" value={search.product ? (productNames.get(search.product) ?? `№${search.product}`) : null} onClear={() => go({ product: undefined })}>
                    {(done) =>
                        (productList.data ?? []).map((p) => (
                            <FilterOption key={p.id} selected={search.product === p.id} onSelect={() => (go({ product: p.id }), done())}>
                                {p.name}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
            </div>
            <ErrorBanner error={subscriptions.error} />
            {subscriptions.isLoading ? (
                <Skeleton className="h-60" />
            ) : rows.length === 0 ? (
                <EmptyState title={all.length === 0 ? "Подписок пока нет" : "Ничего не нашлось"}>
                    {all.length === 0 && canManage && <span>Создайте подписку: выберите событие, условие и шаблон письма.</span>}
                </EmptyState>
            ) : (
                <Box className="overflow-x-auto">
                    <Table aria-label="Подписки">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Подписка</TableHead>
                                <TableHead>Событие</TableHead>
                                <TableHead>Когда</TableHead>
                                <TableHead>Режим</TableHead>
                                <TableHead>Кому</TableHead>
                                <TableHead>Продукты</TableHead>
                                <TableHead className="text-right">За 30 дн.</TableHead>
                                <TableHead className="w-[60px]">Вкл.</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rows.map((r) => (
                                <TableRow key={r.id} data-testid="subscription-row">
                                    <TableCell>
                                        <Link
                                            to="/informing/subscriptions/$subscriptionId"
                                            params={{ subscriptionId: String(r.id) }}
                                            search={search}
                                            className="font-medium hover:underline"
                                        >
                                            {r.name}
                                        </Link>
                                        <div className="text-xs text-muted-foreground">шаблон «{r.templateName ?? "—"}»</div>
                                    </TableCell>
                                    <TableCell>{r.eventName}</TableCell>
                                    <TableCell className="text-zinc-600">
                                        {when(r, definitions.get(r.event))}
                                        {r.condition && <div className="max-w-56 truncate text-xs text-muted-foreground">если {r.condition}</div>}
                                    </TableCell>
                                    <TableCell>
                                        <Badge className={cn(r.mode === "Urgent" && "border-orange-200 bg-orange-50 text-orange-800")}>{modeLabels[r.mode]}</Badge>
                                    </TableCell>
                                    <TableCell className="text-zinc-600">клиент</TableCell>
                                    <TableCell className="text-zinc-600">{products(r, productNames)}</TableCell>
                                    <TableCell className="text-right tabular-nums">{r.sentLast30Days ? r.sentLast30Days.toLocaleString("ru-RU") : "—"}</TableCell>
                                    <TableCell>
                                        <EnabledSwitch row={r} disabled={!canManage} />
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                </Box>
            )}
            <p className="text-xs text-muted-foreground">
                Статистика отправок в <Link to="/informing" className="underline">«Обзоре»</Link>. Условия проверяются в момент отправки: оплаченный платёж напоминания не получит.
            </p>
            {open && <SubscriptionModal subscriptionId={open.id} productId={open.productId} onClose={close} />}
        </PageBody>
    );
}
