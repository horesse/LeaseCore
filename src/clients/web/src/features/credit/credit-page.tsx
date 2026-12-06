import { useState } from "react";
import { Link } from "@tanstack/react-router";
import { useCreditPublishRoute, useCreditQueue, useCreditRoutes } from "@/api/generated/credit/credit";
import type { CreditRouteRequest } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Modal } from "@/components/common/modal";
import { NumberInput } from "@/components/common/number-input";
import { PageBody, PageHeader, SectionPanel, UnderlineTabs } from "@/components/common/page-header";
import { Pagination } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { useProducts } from "@/features/products/api";
import { useEntries } from "@/features/reference/api";
import { formatDate, formatMoment, formatMoney, today } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { useDebounced } from "@/lib/use-debounced";

type Tab = "queue" | "resolved" | "limits";
const tabs: { key: Tab; label: string }[] = [
    { key: "queue", label: "На рассмотрении" },
    { key: "resolved", label: "Решения и протоколы" },
    { key: "limits", label: "Лимиты и согласование" },
];

export function CreditPage() {
    const [tab, setTab] = useState<Tab>("queue");
    const [query, setQuery] = useState("");
    const [page, setPage] = useState(1);
    const [configuring, setConfiguring] = useState(false);
    const { has } = useSession();
    const q = useDebounced(query.trim(), 250);
    const queue = useCreditQueue({ page, q: q || undefined, resolved: tab === "resolved" }, { query: { enabled: tab !== "limits" } });
    const routes = useCreditRoutes(undefined, { query: { enabled: tab === "limits" } });
    const products = useProducts();
    const rows = queue.data?.items ?? [];
    return <PageBody>
        <PageHeader crumbs={[{ label: "Работа" }, { label: "Кредитный комитет" }]} title="Кредитный комитет"
            actions={tab === "limits" && has(Permissions.ProductWrite) && <Button onClick={() => setConfiguring(true)}>Новая редакция лимитов</Button>} />
        <UnderlineTabs items={tabs} current={tab} onSelect={(next) => { setTab(next); setPage(1); }} label="Разделы кредитного комитета" />
        {tab !== "limits" ? <SectionPanel title={tab === "queue" ? "Очередь заявлений" : "Решения"}
            action={<SearchInput aria-label="Заявление или клиент" placeholder="Заявление или клиент" value={query}
                onChange={(e) => { setQuery(e.target.value); setPage(1); }} />}>
            <ErrorBanner error={queue.error} />
            {queue.isLoading && <Skeleton className="h-48" />}
            {queue.data && rows.length === 0 && <EmptyState title="Заявления не найдены" />}
            {rows.length > 0 && <Table>
                <TableHeader><TableRow>{["Заявление", "Клиент и продукт", "Финансирование", "Риск на группу", "Скоринг", "Маршрут", "Голосование / протокол"]
                    .map((label) => <TableHead key={label}>{label}</TableHead>)}</TableRow></TableHeader>
                <TableBody>{rows.map((row) => <TableRow key={row.applicationId} className="align-top">
                    <TableCell><Link className="mono text-primary hover:underline" to="/credit/applications/$applicationId"
                        params={{ applicationId: String(row.applicationId) }}>{row.number}</Link></TableCell>
                    <TableCell>{row.client ?? "—"}<div className="text-muted-foreground">{row.product}</div></TableCell>
                    <TableCell className="tabular">{formatMoney(row.financing)} {row.currency}</TableCell>
                    <TableCell className="tabular">{row.exposure == null ? "—" : `${formatMoney(row.exposure)} ${row.currency}`}</TableCell>
                    <TableCell className="tabular">{row.score ?? "—"}</TableCell>
                    <TableCell><Badge>{row.requiresVote ? "Комитет" : "Менеджер"}</Badge></TableCell>
                    <TableCell>{row.protocol ?? (row.closesAt ? `${row.votes} голосов · до ${formatMoment(row.closesAt)}` : "—")}</TableCell>
                </TableRow>)}</TableBody>
            </Table>}
            {queue.data && <Pagination total={queue.data.total} page={queue.data.page} size={queue.data.pageSize} onPage={setPage} />}
        </SectionPanel> : <SectionPanel title="История редакций">
            <ErrorBanner error={routes.error ?? products.error} />
            {routes.isLoading && <Skeleton className="h-32" />}
            {routes.data?.length === 0 && <EmptyState title="Редакции лимитов ещё не опубликованы" />}
            {!!routes.data?.length && <Table>
                <TableHeader><TableRow>{["Действует с", "Продукт", "Лимит менеджера", "Лимит группы", "Минимальный скоринг", "Кворум", "Опубликовал"]
                    .map((label) => <TableHead key={label}>{label}</TableHead>)}</TableRow></TableHeader>
                <TableBody>{routes.data.map((route) => <TableRow key={route.id}>
                    <TableCell>{formatDate(route.effectiveFrom)}</TableCell>
                    <TableCell>{products.data?.find((p) => p.id === route.productId)?.name ?? route.productId}</TableCell>
                    <TableCell className="tabular">{formatMoney(route.managerLimit)} {route.currency}</TableCell>
                    <TableCell className="tabular">{formatMoney(route.groupLimit)} {route.currency}</TableCell>
                    <TableCell>{route.minimumScore} / 100</TableCell>
                    <TableCell>{route.quorum}</TableCell>
                    <TableCell>{route.publishedBy}</TableCell>
                </TableRow>)}</TableBody>
            </Table>}
        </SectionPanel>}
        {configuring && <LimitDialog onClose={() => setConfiguring(false)} />}
    </PageBody>;
}

function LimitDialog({ onClose }: { onClose: () => void }) {
    const [data, setData] = useState<Partial<CreditRouteRequest>>({ effectiveFrom: today(), currency: "BYN" });
    const products = useProducts();
    const currencies = useEntries("currencies");
    const invalidate = useInvalidate();
    const save = useCreditPublishRoute({ mutation: { onSuccess: () => { void invalidate("/api/credit/routes"); onClose(); } } });
    const set = <K extends keyof CreditRouteRequest>(key: K, value: CreditRouteRequest[K] | undefined) => setData((current) => ({ ...current, [key]: value }));
    const { productId, effectiveFrom, currency, managerLimit, groupLimit, minimumScore, quorum } = data;
    const complete = productId != null && effectiveFrom && currency && managerLimit != null && groupLimit != null && minimumScore != null && quorum != null;
    return <Modal open onClose={() => !save.isPending && onClose()} title="Новая редакция лимитов"
        footer={<><Button variant="outline" disabled={save.isPending} onClick={onClose}>Отмена</Button>
            <Button pending={save.isPending} disabled={!complete} onClick={() => {
                if (complete) save.mutate({ data: { productId, effectiveFrom, currency, managerLimit, groupLimit, minimumScore, quorum } });
            }}>Опубликовать</Button></>}>
        <ErrorBanner error={save.error ?? products.error ?? currencies.error} />
        <div className="grid grid-cols-2 gap-3">
            <Field label="Продукт" htmlFor="credit-limit-product"><SelectField id="credit-limit-product" value={productId ?? ""}
                onChange={(value) => set("productId", value ? Number(value) : undefined)}>
                <option value="">Выберите продукт</option>
                {products.data?.map((product) => <option key={product.id} value={product.id}>{product.name}</option>)}
            </SelectField></Field>
            <Field label="Валюта риска" htmlFor="credit-limit-currency"><SelectField id="credit-limit-currency" value={currency}
                onChange={(value) => set("currency", value)}>
                {currencies.data?.map((entry) => <option key={entry.code} value={entry.code}>{entry.code}</option>)}
            </SelectField></Field>
            <Field label="Действует с" htmlFor="credit-limit-date"><DateInput id="credit-limit-date" value={effectiveFrom} onValueChange={(date) => set("effectiveFrom", date ?? undefined)} /></Field>
            <Field label="Лимит менеджера" htmlFor="credit-limit-manager"><NumberInput id="credit-limit-manager" value={managerLimit}
                onValueChange={(value) => set("managerLimit", value ?? undefined)} /></Field>
            <Field label="Лимит группы" htmlFor="credit-limit-group"><NumberInput id="credit-limit-group" value={groupLimit}
                onValueChange={(value) => set("groupLimit", value ?? undefined)} /></Field>
            <Field label="Минимальный скоринг из 100" htmlFor="credit-limit-score"><NumberInput id="credit-limit-score" value={minimumScore}
                onValueChange={(value) => set("minimumScore", value ?? undefined)} /></Field>
            <Field label="Кворум" htmlFor="credit-limit-quorum"><NumberInput id="credit-limit-quorum" value={quorum}
                onValueChange={(value) => set("quorum", value ?? undefined)} /></Field>
        </div>
    </Modal>;
}
