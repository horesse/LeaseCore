import { useFeatureList } from "@/api/generated/features/features";
import { usePlanList } from "@/api/generated/plans/plans";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageTitle } from "@/components/common/page";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Offer } from "@/features/plans/offer";

/** F1: the paid functions, what each plan offers of them and how many companies have each. */
export function FeaturesPage() {
    const features = useFeatureList();
    const plans = usePlanList();
    const list = plans.data ?? [];

    return (
        <div className="flex flex-col pb-8">
            <PageTitle title="Функции" />
            <div className="flex flex-col gap-5 px-6">
                <p className="text-[13px] text-muted-foreground">
                    Платные функции входят в тариф или докупаются, набор по тарифам меняется без релиза в редакторе тарифа. Пробный период даёт всё, что есть в «Бизнесе».
                </p>
                <ErrorBanner error={features.error ?? plans.error} />
                {features.isLoading || plans.isLoading ? (
                    <Skeleton className="h-64 rounded-lg" />
                ) : (
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead>Функция</TableHead>
                                {list.map((p) => (
                                    <TableHead key={p.code} className="w-40">
                                        {p.name}
                                    </TableHead>
                                ))}
                                <TableHead className="w-28 text-right">Арендаторов</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {(features.data ?? []).map((f) => (
                                <TableRow key={f.code} className="h-auto" data-feature={f.code}>
                                    <TableCell className="py-2.5">
                                        <span className="flex flex-col gap-0.5">
                                            <span className="font-medium">{f.name}</span>
                                            <span className="text-xs text-muted-foreground">{f.description}</span>
                                            <span className="font-mono text-xs text-muted-foreground">{f.code}</span>
                                        </span>
                                    </TableCell>
                                    {list.map((p) => (
                                        <TableCell key={p.code}>
                                            <Offer availability={f.plans[p.code] ?? "None"} price={p.features.find((x) => x.feature === f.code)?.addOnPrice} />
                                        </TableCell>
                                    ))}
                                    <TableCell className="text-right tabular-nums">{f.tenants}</TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                )}
                <section className="flex flex-col gap-2 rounded-xl border bg-card px-5 py-4">
                    <h2 className="text-sm font-semibold">Бесплатно в любом тарифе</h2>
                    <p className="text-[13px] text-muted-foreground">Ядро лизинга не выключается: сделки и заявления, договоры и редакции, график и платежи, разнесение и пени в любой валюте, лица, продукты, НСИ, печать, роли, журнал изменений и поиск. Его объём ограничат только квоты.</p>
                </section>
            </div>
        </div>
    );
}
