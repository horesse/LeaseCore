import { useState } from "react";
import { Link } from "@tanstack/react-router";
import { useOverdueContacts, useOverdueQueue, useOverdueRecordContact } from "@/api/generated/billing/billing";
import type { ContactMethod, OverdueRow } from "@/api/generated/model";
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
import { Button } from "@/components/ui/button";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { formatDate, formatMoney, formatMoment } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";

const methods: Record<ContactMethod, string> = { Call: "Звонок", Letter: "Письмо", Meeting: "Встреча", Other: "Другое" };

export function OverduePage({ initialQuery = "" }: { initialQuery?: string }) {
    const [band, setBand] = useState("all");
    const [query, setQuery] = useState(initialQuery);
    const [page, setPage] = useState(1);
    const [selected, setSelected] = useState<OverdueRow | null>(null);
    const q = useDebounced(query.trim(), 250);
    const result = useOverdueQueue({ band: band === "all" ? undefined : Number(band), q: q || undefined, page });
    const { queue, totals, bands } = result.data ?? {};
    const tabs = [{ key: "all", label: "Вся просрочка" }, ...(bands ?? []).map((b) => ({
        key: String(b.minDays), label: b.maxDays ? `${b.minDays}–${b.maxDays} дней` : "Больше 90 дней", count: b.count,
    }))];
    return (
        <PageBody>
            <PageHeader crumbs={[{ label: "Платежи", to: "/payments" }, { label: "Просрочка" }]} title="Просрочка">
                Очередь работы с должниками
            </PageHeader>
            <UnderlineTabs items={tabs} current={band} onSelect={(next) => { setBand(next); setPage(1); }} label="Возраст просрочки" />
            <SectionPanel title="Договоры с просрочкой"
                action={<SearchInput aria-label="Договор или клиент" value={query}
                    onChange={(event) => { setQuery(event.target.value); setPage(1); }} placeholder="Договор или клиент" />}>
                <ErrorBanner error={result.error} />
                {result.isLoading && <Skeleton className="h-48" />}
                {queue && queue.items.length === 0 && <EmptyState title="Просроченных договоров нет" />}
                {queue && queue.items.length > 0 && <>
                    <p className="text-sm text-muted-foreground">Всего просрочено <strong className="tabular text-foreground">
                        {totals?.map((t) => `${formatMoney(t.amount)} ${t.currency}`).join(" · ")}
                    </strong></p>
                    <div className="overflow-auto">
                        <Table>
                            <TableHeader><TableRow>{["Договор", "Клиент", "Просрочено", "Дней", "Пени", "Обещание", "Последний контакт", "Следующий шаг", ""]
                                .map((label, index) => <TableHead key={index}>{label}</TableHead>)}</TableRow></TableHeader>
                            <TableBody>{queue.items.map((row) => {
                                const contact = row.lastContact;
                                return <TableRow key={row.contractId} className="align-top">
                                    <TableCell><Link className="mono text-primary hover:underline" to="/contracts/$contractId"
                                        params={{ contractId: String(row.contractId) }} search={{ tab: "payments" }}>{row.contractNumber}</Link></TableCell>
                                    <TableCell>{row.clientName}</TableCell>
                                    <TableCell className="tabular whitespace-nowrap text-red-700">{formatMoney(row.amount)} {row.currency}</TableCell>
                                    <TableCell className="tabular">{row.days}</TableCell>
                                    <TableCell className="tabular whitespace-nowrap">{formatMoney(row.penalty)} {row.currency}</TableCell>
                                    <TableCell>{contact?.promiseOn && contact.promiseAmount !== null
                                        ? <>{formatDate(contact.promiseOn)}<br />{formatMoney(contact.promiseAmount)} {row.currency}</> : "—"}</TableCell>
                                    <TableCell>{contact ? <>{methods[contact.method]} · {formatDate(contact.recordedAt)}
                                        <div className="line-clamp-2 text-muted-foreground">{contact.note}</div></> : "—"}</TableCell>
                                    <TableCell>{contact?.nextStep ?? "—"}{contact?.nextOn && <div>{formatDate(contact.nextOn)}</div>}</TableCell>
                                    <TableCell><Button size="sm" variant="outline" onClick={() => setSelected(row)}>
                                        {row.canRecordContact ? "Записать контакт" : "История"}
                                    </Button></TableCell>
                                </TableRow>;
                            })}</TableBody>
                        </Table>
                    </div>
                    <Pagination total={queue.total} page={queue.page} size={queue.pageSize} onPage={setPage} />
                </>}
            </SectionPanel>
            {selected && <ContactDialog row={selected} onClose={() => setSelected(null)} />}
        </PageBody>
    );
}

function ContactDialog({ row, onClose }: { row: OverdueRow; onClose: () => void }) {
    const [method, setMethod] = useState<ContactMethod>("Call");
    const [note, setNote] = useState("");
    const [promiseOn, setPromiseOn] = useState<string | null>(null);
    const [promiseAmount, setPromiseAmount] = useState<number | null>(null);
    const [nextOn, setNextOn] = useState<string | null>(null);
    const [nextStep, setNextStep] = useState("");
    const invalidate = useInvalidate();
    const contacts = useOverdueContacts(row.contractId);
    const record = useOverdueRecordContact({
        mutation: { onSuccess: () => { void invalidate("/api/billing/overdue", `/api/billing/contracts/${row.contractId}/contacts`); onClose(); } },
    });
    return <Modal open onClose={() => !record.isPending && onClose()} title={`Работа с просрочкой · ${row.contractNumber}`}
        footer={<>
            <Button variant="outline" disabled={record.isPending} onClick={onClose}>Закрыть</Button>
            {row.canRecordContact && <Button pending={record.isPending} disabled={!note.trim() || (!!promiseOn !== (promiseAmount !== null)) || (!!nextOn && !nextStep.trim())}
                onClick={() => record.mutate({ contractId: row.contractId, data: { method, note, promiseOn, promiseAmount, nextOn, nextStep: nextStep || null } })}>Сохранить контакт</Button>}
        </>}>
        <ErrorBanner error={record.error ?? contacts.error} />
        {row.canRecordContact && <div className="grid grid-cols-2 gap-3">
            <Field label="Канал"><SelectField value={method} onChange={(value) => setMethod(value as ContactMethod)}>
                {Object.entries(methods).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
            </SelectField></Field>
            <Field label="Обещанная дата оплаты"><DateInput value={promiseOn} onValueChange={setPromiseOn} /></Field>
            <Field label={`Обещанная сумма, ${row.currency}`}><NumberInput value={promiseAmount} onValueChange={setPromiseAmount} /></Field>
            <Field label="Дата следующего шага"><DateInput value={nextOn} onValueChange={setNextOn} /></Field>
            <Field label="Итог контакта" className="col-span-2"><Textarea value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} /></Field>
            <Field label="Следующий шаг" className="col-span-2"><Textarea value={nextStep} maxLength={500} onChange={(e) => setNextStep(e.target.value)} /></Field>
        </div>}
        <h3 className="font-medium">История контактов</h3>
        {contacts.isLoading && <Skeleton className="h-12" />}
        {contacts.data?.length === 0 && <p className="text-sm text-muted-foreground">Контактов пока нет.</p>}
        <ol className="flex max-h-56 flex-col gap-2 overflow-auto text-sm">
            {contacts.data?.map((contact) => <li key={contact.id} className="border-t pt-2">
                <strong>{methods[contact.method]}</strong> · {formatMoment(contact.recordedAt)} · {contact.recordedByName ?? "—"}
                <p className="whitespace-pre-wrap">{contact.note}</p>
                {contact.promiseOn && contact.promiseAmount !== null && <p>Обещал оплатить {formatMoney(contact.promiseAmount)} {row.currency} до {formatDate(contact.promiseOn)}</p>}
                {contact.nextStep && <p className="text-muted-foreground">{contact.nextStep}{contact.nextOn && ` · ${formatDate(contact.nextOn)}`}</p>}
            </li>)}
        </ol>
    </Modal>;
}
