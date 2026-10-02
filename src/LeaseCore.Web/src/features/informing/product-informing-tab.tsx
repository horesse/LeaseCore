import * as React from "react";
import { Link } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { useSubscriptionList, useSubscriptionListForProduct } from "@/api/generated/informing/informing";
import { describeWhen, modeLabels, useCatalog, useProductSubscriptionMutations } from "./api";
import { useCanManageInforming } from "./subscriptions-page";

/**
 * Product → «Информирование»: the letters clients get on the contracts of this product. A subscription is bound to the
 * product, not to a version; a shared one can be switched off here for this product only.
 */
export function ProductInformingTab({ productId }: { productId: number }) {
    const rows = useSubscriptionListForProduct(productId);
    const all = useSubscriptionList();
    const catalog = useCatalog();
    const { toggle, bind } = useProductSubscriptionMutations();
    const canManage = useCanManageInforming();
    const [binding, setBinding] = React.useState("");
    const definitions = new Map((catalog.data?.events ?? []).map((e) => [e.event, e]));
    const others = (all.data ?? []).filter((s) => !(rows.data ?? []).some((r) => r.id === s.id));

    return (
        <div className="flex flex-col gap-4">
            <p className="text-[13px] text-muted-foreground">
                Какие письма получают клиенты по договорам этого продукта. Подписки привязаны к продукту, а не к версии: новая версия наследует их.
            </p>
            <ErrorBanner error={rows.error ?? toggle.error ?? bind.error} />
            {rows.isLoading ? (
                <Skeleton className="h-32" />
            ) : !rows.data?.length ? (
                <EmptyState title="Подписок для продукта нет">Клиенты по договорам этого продукта писем не получают.</EmptyState>
            ) : (
                <Table aria-label="Подписки продукта">
                    <TableHeader>
                        <TableRow>
                            <TableHead>Подписка</TableHead>
                            <TableHead>Когда</TableHead>
                            <TableHead className="w-24">Режим</TableHead>
                            <TableHead className="w-40">Откуда</TableHead>
                            <TableHead className="w-44">Для этого продукта</TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {rows.data.map((r) => (
                            <TableRow key={r.id}>
                                <TableCell>
                                    <Link to="/informing/subscriptions/$subscriptionId" params={{ subscriptionId: String(r.id) }} className="font-medium hover:underline">
                                        {r.name}
                                    </Link>
                                    <div className="text-xs text-muted-foreground">
                                        {r.eventName}
                                        {r.templateName && ` · шаблон «${r.templateName}»`}
                                    </div>
                                </TableCell>
                                <TableCell className="text-[13px]">{describeWhen(definitions.get(r.event), r.offsetDays)}</TableCell>
                                <TableCell>
                                    <Badge variant={r.mode === "Urgent" ? "warning" : "outline"}>{modeLabels[r.mode]}</Badge>
                                </TableCell>
                                <TableCell className="text-[13px]">{r.forAllProducts ? "Общая для всех продуктов" : "Привязана к продукту"}</TableCell>
                                <TableCell>
                                    <label className="flex items-center gap-2 text-[13px]">
                                        <Switch
                                            aria-label={`${r.name} для этого продукта`}
                                            checked={r.enabledForProduct}
                                            disabled={!canManage || toggle.isPending}
                                            onCheckedChange={(enabled) => toggle.mutate({ productId, id: r.id, data: { enabled } })}
                                        />
                                        {!r.enabled ? "подписка выключена" : r.enabledForProduct ? "Включена" : "Отключена"}
                                    </label>
                                </TableCell>
                            </TableRow>
                        ))}
                    </TableBody>
                </Table>
            )}
            {canManage && (
                <div className="flex items-center gap-2">
                    <Button variant="outline" asChild>
                        <Link to="/informing/subscriptions/new" search={{ product: productId }}>
                            <Plus aria-hidden /> Новая подписка для продукта
                        </Link>
                    </Button>
                    {others.length > 0 && (
                        <>
                            <NativeSelect aria-label="Подписка для привязки" className="w-72" value={binding} onChange={(e) => setBinding(e.target.value)}>
                                <option value="">Привязать существующую…</option>
                                {others.map((s) => (
                                    <option key={s.id} value={s.id}>
                                        {s.name}
                                    </option>
                                ))}
                            </NativeSelect>
                            <Button variant="outline" disabled={!binding} pending={bind.isPending} onClick={() => bind.mutate({ productId, id: Number(binding) }, { onSuccess: () => setBinding("") })}>
                                Привязать
                            </Button>
                        </>
                    )}
                </div>
            )}
            <p className="text-xs text-muted-foreground">Общую подписку можно отключить только для этого продукта: у остальных она останется.</p>
        </div>
    );
}
