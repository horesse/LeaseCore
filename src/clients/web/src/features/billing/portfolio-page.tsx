import { useState } from "react";
import { usePortfolioSummary } from "@/api/generated/billing/billing";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { PageBody, PageHeader, SectionPanel } from "@/components/common/page-header";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatDate, formatMoney } from "@/lib/format";

function Header({ columns }: { columns: string[] }) {
    return <TableHeader><TableRow>{columns.map((label) => <TableHead key={label}>{label}</TableHead>)}</TableRow></TableHeader>;
}

export function PortfolioPage() {
    const [range, setRange] = useState<{ from?: string; to?: string }>({});
    const [from, setFrom] = useState<string | null>(null);
    const [to, setTo] = useState<string | null>(null);
    const query = usePortfolioSummary(range);
    const report = query.data;
    return <PageBody>
        <PageHeader crumbs={[{ label: "Платежи", to: "/payments" }, { label: "Портфель" }]} title="Аналитика портфеля">
            {report && <>Данные на {formatDate(report.date)}</>}
        </PageHeader>
        <ErrorBanner error={query.error} />
        {query.isLoading && <Skeleton className="h-52" />}
        {report && <SectionPanel title="Остатки и просрочка">
            {report.balances.length === 0 ? <EmptyState title="Лицевых счетов пока нет" /> : <Table>
                <Header columns={["Валюта", "Лицевых счетов", "Непогашенные начисления", "Счетов с просрочкой", "Просрочено", "Аванс"]} />
                <TableBody>{report.balances.map((row) => <TableRow key={row.currency} className="tabular">
                    <TableCell>{row.currency}</TableCell><TableCell>{row.contracts}</TableCell><TableCell>{formatMoney(row.outstanding)}</TableCell>
                    <TableCell>{row.overdueContracts}</TableCell><TableCell>{formatMoney(row.overdue)}</TableCell><TableCell>{formatMoney(row.advance)}</TableCell>
                </TableRow>)}</TableBody>
            </Table>}
        </SectionPanel>}
        <SectionPanel title="Движение денег по лицевым счетам">
            <form className="flex flex-wrap items-end gap-3" onSubmit={(event) => {
                event.preventDefault();
                setRange({ from: from ?? undefined, to: to ?? undefined });
            }}>
                <Field label="Период с" htmlFor="portfolio-from"><DateInput id="portfolio-from" className="w-[140px]" value={from ?? report?.from} onValueChange={setFrom} /></Field>
                <Field label="Период по" htmlFor="portfolio-to"><DateInput id="portfolio-to" className="w-[140px]" value={to ?? report?.to} onValueChange={setTo} /></Field>
                <Button type="submit" pending={query.isFetching} disabled={!!(from && to && from > to)}>Показать</Button>
            </form>
            {report && (report.cash.length === 0 ? <EmptyState title="За период нет операций" /> : <Table>
                <Header columns={["Валюта", "Получено", "Возвращено", "Чистый поток"]} />
                <TableBody>{report.cash.map((row) => <TableRow key={row.currency} className="tabular">
                    <TableCell>{row.currency}</TableCell><TableCell>{formatMoney(row.received)}</TableCell>
                    <TableCell>{formatMoney(row.refunded)}</TableCell><TableCell>{formatMoney(row.net)}</TableCell>
                </TableRow>)}</TableBody>
            </Table>)}
        </SectionPanel>
        {report && <SectionPanel title="Предстоящие начисления по месяцам">
            {report.maturities.length === 0 ? <EmptyState title="Предстоящих начислений нет" /> : <Table>
                <Header columns={["Месяц", "Валюта", "Начислений", "К оплате"]} />
                <TableBody>{report.maturities.map((row) => <TableRow key={`${row.from}-${row.currency}`} className="tabular">
                    <TableCell>{formatDate(row.from).slice(3)}</TableCell><TableCell>{row.currency}</TableCell>
                    <TableCell>{row.charges}</TableCell><TableCell>{formatMoney(row.outstanding)}</TableCell>
                </TableRow>)}</TableBody>
            </Table>}
        </SectionPanel>}
    </PageBody>;
}
