import * as React from "react";
import { Link } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import { usePlanList } from "@/api/generated/plans/plans";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageTitle } from "@/components/common/page";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatMoney } from "@/lib/format";
import { useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { Pill } from "@/features/clusters/cluster-parts";
import { Offer } from "./offer";
import { NewPlanDialog } from "./plan-dialogs";

/** B1: the plans as cards and their comparison by paid function. */
export function PlansPage() {
    const { managePlans } = useSession();
    const plans = usePlanList();
    const [creating, setCreating] = React.useState(false);
    const list = plans.data ?? [];

    return (
        <div className="flex flex-col pb-8">
            <PageTitle title="Тарифы">
                {managePlans && (
                    <Button onClick={() => setCreating(true)}>
                        <Plus aria-hidden />
                        Новый тариф
                    </Button>
                )}
            </PageTitle>
            <div className="flex flex-col gap-5 px-6">
                <ErrorBanner error={plans.error} />
                {plans.isLoading ? (
                    <Skeleton className="h-40 rounded-xl" />
                ) : (
                    <>
                        <div className="grid grid-cols-4 gap-4">
                            {list.map((p) => (
                                <Link
                                    key={p.code}
                                    to="/plans/$code"
                                    params={{ code: p.code }}
                                    data-plan={p.code}
                                    className={cn(
                                        "flex flex-col gap-1 rounded-xl border bg-card px-5 py-4 outline-none hover:border-zinc-400 focus-visible:ring-[3px] focus-visible:ring-ring/50",
                                        p.archived && "border-dashed",
                                    )}
                                >
                                    <span className="flex items-baseline justify-between">
                                        <span className="text-[15px] font-semibold">{p.name}</span>
                                        <span className="text-xs text-muted-foreground">{p.tenants} арендат.</span>
                                    </span>
                                    <span className="text-[24px] font-semibold tracking-tight">
                                        {p.priceFrom && <span className="text-sm font-normal text-muted-foreground">от </span>}
                                        {formatMoney(p.monthlyPrice)}
                                    </span>
                                    <span className="flex items-center justify-between gap-2">
                                        <span className="text-xs text-muted-foreground">{p.trial ? "BYN · 14 дней" : "BYN в месяц без НДС"}</span>
                                        {p.archived && <Pill tone="zinc">снят с продажи</Pill>}
                                    </span>
                                </Link>
                            ))}
                        </div>
                        <section className="flex flex-col gap-3">
                            <h2 className="text-sm font-semibold">Сравнение</h2>
                            <Table>
                                <TableHeader>
                                    <TableRow>
                                        <TableHead>Функция</TableHead>
                                        {list.map((p) => (
                                            <TableHead key={p.code} className="w-44">
                                                {p.name}
                                                {p.archived && <span className="font-normal text-muted-foreground"> · снят</span>}
                                            </TableHead>
                                        ))}
                                    </TableRow>
                                </TableHeader>
                                <TableBody>
                                    {(list[0]?.features ?? []).map((f) => (
                                        <TableRow key={f.feature}>
                                            <TableCell className="font-medium">{f.name}</TableCell>
                                            {list.map((p) => {
                                                const offer = p.features.find((x) => x.feature === f.feature);
                                                return (
                                                    <TableCell key={p.code}>
                                                        <Offer availability={offer?.availability ?? "None"} price={offer?.addOnPrice} />
                                                    </TableCell>
                                                );
                                            })}
                                        </TableRow>
                                    ))}
                                </TableBody>
                            </Table>
                            <p className="text-xs text-muted-foreground">
                                Ядро лизинга есть в любом тарифе, подробно в{" "}
                                <Link to="/features" className="underline">
                                    Функциях
                                </Link>
                                . Цены без НДС. Правка тарифа сразу меняет функции всех его арендаторов.
                            </p>
                        </section>
                    </>
                )}
            </div>
            {creating && <NewPlanDialog plans={list} open onOpenChange={(open) => !open && setCreating(false)} />}
        </div>
    );
}
