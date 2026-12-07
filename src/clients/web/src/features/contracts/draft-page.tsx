import { PageBody, PageHeader, SectionPanel } from "@/components/common/page-header";
import { useUnsavedForm } from "@/lib/use-unsaved-form";
import { Modal } from "@/components/common/modal";
import * as React from "react";
import { Link, useMatch, useNavigate } from "@tanstack/react-router";
import { AlertCircle, ArrowLeft, Info, Lock, Plus, RefreshCw, Trash2 } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import { revisionReleaseDraftLock, revisionTakeDraftLock, useContractGet } from "@/api/generated/contracts/contracts";
import type { ContractDto as Contract, DraftDto as Draft, DraftInput, FieldChange, ItemSnapshot, ParticipantRole, ScheduleType } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { EditLockBanner, useEditLock } from "@/components/common/edit-lock";
import { ErrorBanner } from "@/components/common/error-banner";
import { groupItemsByType, ItemTypePicker } from "@/components/common/item-type-picker";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { Breadcrumbs } from "@/components/common/page";
import { PartyPicker } from "@/components/common/party-picker";
import { EMPTY, formatDate, formatMoment, formatMoney, formatNumber, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { ScheduleLines } from "@/features/applications/schedule-preview";
import { useEntries } from "@/features/reference/api";
import { formatCharacteristic } from "./api";
import { useDraft, useDraftDiff, useDraftMutations } from "./revisions-api";

// CTR-3, CTR-4, CTR-6, SCH-4: the draft of a supplementary agreement on a page of its own (design «Договор: правка на
// отдельной странице»): sections on the left, the comparison with the previous revision, the preliminary calculation
// and the versions on the right, save and sign at the bottom. Only the fields of the agreement's kind are editable.

interface Form {
    signedOn: string | null;
    effectiveFrom: string | null;
    basis: string;
    termMonths: number | null;
    scheduleType: ScheduleType;
    paymentDay: number | null;
    buyoutPercent: number | null;
    seasonal: (number | null)[];
    rates: (number | null)[];
    /** SCH-7: the reimbursement by payment number, or null for the calculated schedule. */
    manual: Record<number, number | null> | null;
    items: { index: number; values: Record<string, unknown> }[];
    /** The snapshot and the draft input carry the role as a string. */
    participants: { role: string; partyId: number | null }[];
}

function formOf(draft: Draft): Form {
    const { terms, items, participants } = draft.snapshot;
    return {
        signedOn: draft.signedOn,
        effectiveFrom: draft.effectiveFrom,
        basis: draft.basis ?? "",
        termMonths: terms.termMonths,
        scheduleType: terms.scheduleType,
        paymentDay: terms.paymentDay,
        buyoutPercent: terms.buyoutPercent,
        seasonal: terms.seasonalCoefficients ?? Array<number>(12).fill(1),
        rates: items.map((i) => i.rate.value),
        manual: terms.manualPrincipal ? Object.fromEntries(terms.manualPrincipal.map((m) => [m.number, m.principal])) : null,
        items: items.map((i) => ({ index: i.index, values: { ...i.values } })),
        participants: participants.map((p) => ({ role: p.role, partyId: p.card.party.id })),
    };
}

const scheduleTypes: { value: ScheduleType; label: string }[] = [
    { value: "Annuity", label: "Аннуитетный" },
    { value: "Differentiated", label: "Дифференцированный" },
    { value: "Seasonal", label: "Сезонный" },
];

const roles: { value: NonNullable<ParticipantRole>; label: string }[] = [
    { value: "Guarantor", label: "Поручитель" },
    { value: "CoLessee", label: "Солизингополучатель" },
    { value: "Agent", label: "Агент" },
];

const months = ["янв", "фев", "мар", "апр", "май", "июн", "июл", "авг", "сен", "окт", "ноя", "дек"];

const sections = [
    { id: "parties", title: "Стороны", prefixes: ["client.", "participants"] },
    { id: "asset", title: "Предмет лизинга", prefixes: ["items["] },
    { id: "terms", title: "Финансовые условия", prefixes: ["terms."] },
    { id: "dates", title: "Даты редакции", prefixes: ["signedOn", "effectiveFrom", "basis"] },
];

/** CTR-8: the lock of a contract's draft. */
const draftLock = { take: revisionTakeDraftLock, release: revisionReleaseDraftLock };

const sectionOf = (path: string) => sections.find((s) => s.prefixes.some((p) => path.startsWith(p)) && !(s.id === "asset" && path.endsWith(".rate")))?.id ?? (path.endsWith(".rate") ? "terms" : "dates");

export function DraftPage({ contractId }: { contractId: number }) {
    const contract = useContractGet(contractId);
    const draft = useDraft(contractId);
    const crumbs = [{ label: "Договоры", to: "/contracts" }, { label: contract.data?.number ?? "Договор" }, { label: "Новая редакция" }];
    if (contract.error || draft.error) {
        return (
            <>
                <Breadcrumbs items={crumbs} />
                <div className="p-6">
                    <ErrorBanner error={contract.error ?? draft.error} />
                </div>
            </>
        );
    }
    if (!contract.data || draft.data === undefined) {
        return (
            <div className="flex flex-col gap-3 p-6">
                <Skeleton className="h-8 w-96" />
                <Skeleton className="h-96" />
            </div>
        );
    }
    if (draft.data === null) {
        return (
            <>
                <Breadcrumbs items={crumbs} />
                <div className="flex flex-col items-start gap-3 p-8 text-sm">
                    <p>У договора нет черновика допсоглашения.</p>
                    <Link to="/contracts/$contractId" params={{ contractId: String(contractId) }} search={{ tab: "revisions" }} className="underline">
                        К редакциям договора
                    </Link>
                </div>
            </>
        );
    }
    return <DraftEditor key={draft.data.id} contract={contract.data} draft={draft.data} />;
}

function DraftEditor({ contract, draft }: { contract: Contract; draft: Draft }) {
    const toast = useToast();
    const navigate = useNavigate();
    const itemMatch = useMatch({ from: "/contracts/$contractId/draft/items/$itemNumber", shouldThrow: false });
    const itemIndex = itemMatch ? Number(itemMatch.params.itemNumber) - 1 : undefined;
    const contractId = String(contract.id);
    const [itemTypeKey, setItemTypeKey] = React.useState<string>();
    const openItem = (position: number) => void navigate({ to: "/contracts/$contractId/draft/items/$itemNumber",
        params: { contractId, itemNumber: String(position + 1) } });
    const backToDraft = () => {
        const item = itemIndex !== undefined ? draft.snapshot.items[itemIndex] : undefined;
        if (item) setItemTypeKey(String(item.assetTypeId));
        void navigate({ to: "/contracts/$contractId/draft", params: { contractId }, hash: "asset" });
    };
    // ORG-20: the draft is worked on by whoever the server lets revise the contract.
    const mayRevise = contract.actions.includes("Revise");
    // CTR-8: one editor of a draft at a time; the others see who holds it.
    const { lock, lockedByOther, takeOver } = useEditLock({ api: draftLock, id: contract.id }, mayRevise);
    const canEdit = mayRevise && !lockedByOther;
    const mutations = useDraftMutations(contract.id);
    const [form, setForm] = React.useState<Form>(() => formOf(draft));
    const [saved, setSaved] = React.useState<Form>(() => formOf(draft));
    const [errors, setErrors] = React.useState<Record<string, string[]>>({});
    const [error, setError] = React.useState<unknown>(null);
    const [showSchedule, setShowSchedule] = React.useState(false);
    const [dialog, setDialog] = React.useState<"sign" | "discard" | null>(null);
    const dirty = JSON.stringify(form) !== JSON.stringify(saved);
    const allowNavigation = useUnsavedForm(dirty, `/contracts/${contract.id}/draft`);
    const editable = new Set(draft.editable);
    const busy = mutations.save.isPending || mutations.sign.isPending || mutations.rollback.isPending || mutations.discard.isPending;
    const conflict = error instanceof ApiError && error.status === 409;

    const reset = (next: Draft) => {
        const f = formOf(next);
        setForm(f);
        setSaved(f);
        setErrors({});
        setError(null);
    };

    const input = (refreshClient = false): DraftInput => ({
        signedOn: form.signedOn ?? "",
        effectiveFrom: form.effectiveFrom ?? "",
        basis: form.basis.trim() || null,
        ...(editable.has("Terms") && {
            terms: {
                termMonths: form.termMonths ?? 0,
                scheduleType: form.scheduleType,
                paymentDay: form.paymentDay ?? 0,
                buyoutPercent: form.buyoutPercent ?? 0,
                seasonalCoefficients: form.scheduleType === "Seasonal" ? form.seasonal.map((c) => c ?? 0) : null,
                rates: form.rates.map((r) => r ?? 0),
                manualPrincipal: form.manual ? Object.entries(form.manual).map(([n, p]) => ({ number: Number(n), principal: p ?? 0 })) : null,
            },
        }),
        ...(editable.has("Items") && { items: form.items }),
        ...(editable.has("Participants") && { participants: form.participants.filter((p) => p.partyId !== null).map((p) => ({ role: p.role, partyId: p.partyId! })) }),
        refreshClient,
    });

    const save = async (refreshClient = false) => {
        if (!form.signedOn || !form.effectiveFrom) {
            setErrors({ ...(form.signedOn ? {} : { signedOn: ["Укажите дату."] }), ...(form.effectiveFrom ? {} : { effectiveFrom: ["Укажите дату."] }) });
            return null;
        }
        try {
            const next = await mutations.save.mutateAsync({ version: draft.version, input: input(refreshClient) });
            reset(next);
            toast.success(`Черновик сохранён, версия ${next.version}`);
            return next;
        } catch (e) {
            setError(e);
            setErrors(e instanceof ApiError ? e.fieldErrors : {});
            return null;
        }
    };

    const rollback = async (to: number) => {
        try {
            const next = await mutations.rollback.mutateAsync({ version: draft.version, to });
            reset(next);
            toast.success(`Черновик возвращён к версии ${to}`);
        } catch (e) {
            setError(e);
        }
    };

    const sign = async () => {
        try {
            const signed = await mutations.sign.mutateAsync(draft.version);
            toast.success(`Редакция ${draft.number} подписана`);
            void navigate({ to: "/contracts/$contractId", params: { contractId: String(signed.id) }, search: { tab: "revisions" } });
        } catch (e) {
            setDialog(null);
            setError(e);
        }
    };

    const discard = async () => {
        await mutations.discard.mutateAsync({ id: contract.id });
        allowNavigation();
        toast.success("Черновик удалён");
        void navigate({ to: "/contracts/$contractId", params: { contractId: String(contract.id) }, search: { tab: "revisions" } });
    };

    const set = <K extends keyof Form>(key: K, value: Form[K]) => setForm((f) => ({ ...f, [key]: value }));
    const errorCount = Object.keys(errors).length;
    const orphanErrors = Object.entries(errors).filter(([path]) => path.startsWith("client.") || path === "participants" || /^items\[\d+\]$/.test(path));
    const retro = form.effectiveFrom !== null && form.signedOn !== null && form.effectiveFrom < form.signedOn;

    if (itemIndex !== undefined) {
        const item = Number.isSafeInteger(itemIndex) ? draft.snapshot.items[itemIndex] : undefined;
        const editItem = editable.has("Items") && canEdit;
        return <PageBody className="min-h-full">
            <PageHeader crumbs={[{ label: "Договоры", to: "/contracts" }, { label: contract.number }, { label: "Черновик редакции" }]}
                title={item ? `Предмет ${itemIndex + 1} из ${draft.snapshot.items.length}` : "Предмет не найден"}
                actions={<Button variant="outline" onClick={backToDraft}><ArrowLeft />К предметам редакции</Button>}>
                {item?.assetTypeName}
            </PageHeader>
            <ErrorBanner error={error} />
            {item && <>
                <SectionPanel title="Характеристики предмета">
                    <ItemFields item={item} count={draft.snapshot.items.length} currency={draft.snapshot.terms.currency}
                        values={form.items[itemIndex]?.values ?? item.values}
                        onChange={(values) => set("items", form.items.map((row, i) => i === itemIndex ? { ...row, values } : row))}
                        editable={editItem} errors={errors} onDate={form.signedOn ?? today()} />
                </SectionPanel>
                <div className="flex flex-wrap justify-between gap-2 border bg-card p-3">
                    <div className="flex gap-2">
                        <Button variant="outline" disabled={itemIndex === 0} onClick={() => openItem(itemIndex - 1)}>Предыдущий</Button>
                        <Button variant="outline" disabled={itemIndex >= draft.snapshot.items.length - 1} onClick={() => openItem(itemIndex + 1)}>Следующий</Button>
                    </div>
                    <div className="flex items-center gap-2">
                        {dirty && <span className="text-xs text-muted-foreground">Есть несохранённые изменения</span>}
                        {editItem && <Button variant="outline" disabled={!dirty || busy} onClick={() => void save()}>Сохранить</Button>}
                        <Button onClick={backToDraft}>{editItem ? "Готово" : "К редакции"}</Button>
                    </div>
                </div>
            </>}
        </PageBody>;
    }

    return (
        <PageBody className="min-h-full !pb-0">
            <PageHeader crumbs={[{ label: "Договоры", to: "/contracts" }, { label: contract.number, to: "/contracts/" + contract.id }, { label: "Новая редакция" }]}
                title={<>Договор <span className="mono">{contract.number}</span></>}>
                <div className="flex flex-wrap items-center gap-2 pt-1">
                    <Badge variant="draft" data-testid="draft-badge">Черновик редакции {draft.number}</Badge>
                    <span>{draft.kindName} · {contract.clientName} · {contract.productName} · {contract.currency} · на основе редакции {draft.base.number}</span>
                </div>
            </PageHeader>

            <div className="flex grow gap-4">
                <nav aria-label="Разделы редакции" className="sticky top-4 flex w-[176px] shrink-0 flex-col self-start border bg-card text-[13px]">
                    {sections.map((s) => {
                        const count = Object.keys(errors).filter((p) => sectionOf(p) === s.id).length;
                        return (
                            <a key={s.id} href={`#${s.id}`} className="flex min-h-9 items-center justify-between border-b border-zinc-100 px-2.5 py-1.5 text-zinc-600 last:border-b-0 hover:bg-secondary hover:text-foreground">
                                {s.title}
                                {count > 0 && <span className="text-red-700">{count}</span>}
                            </a>
                        );
                    })}
                </nav>

                <div className="flex min-w-0 grow flex-col gap-5">
                    {conflict ? (
                        <div role="alert" className="flex items-center gap-3 border border-amber-200 bg-amber-50 px-4 py-3 text-[13px] text-amber-900">
                            <AlertCircle className="size-4 shrink-0" aria-hidden />
                            <span className="grow">{(error as ApiError).summary}</span>
                        </div>
                    ) : (
                        error !== null && errorCount === 0 && <ErrorBanner error={error} />
                    )}
                    {orphanErrors.length > 0 && (
                        <div role="alert" className="border border-red-200 bg-red-50 px-4 py-3 text-[13px] text-red-800">
                            {orphanErrors.flatMap(([, m]) => m).join(" ")}
                        </div>
                    )}
                    <EditLockBanner lock={lock} onTakeOver={() => void takeOver()} />
                    {!mayRevise && <p className="text-[13px] text-muted-foreground">Черновик правит менеджер сделки. У вас доступ только на чтение.</p>}

                    <Section id="parties" title="Стороны" locked={!editable.has("Details") && !editable.has("Participants")}>
                        <div className="grid grid-cols-2 gap-4">
                            <Fact label="Лизингополучатель">
                                <span className="font-medium">{draft.snapshot.client.party.displayName}</span>
                            </Fact>
                            <Fact label="УНП">{draft.snapshot.client.party.unp ?? EMPTY}</Fact>
                        </div>
                        {editable.has("Details") && (
                            <div className="flex items-center gap-3 bg-zinc-50 px-3.5 py-3 text-[13px] text-zinc-700">
                                <span className="grow">Реквизиты клиента правятся в его карточке. Допсоглашение берёт их оттуда на дату подписания.</span>
                                <Button variant="outline" size="sm" disabled={!canEdit || busy} onClick={() => void save(true)}>
                                    <RefreshCw className="size-4" aria-hidden />
                                    Взять реквизиты из карточки
                                </Button>
                            </div>
                        )}
                        {editable.has("Participants") ? (
                            <Participants value={form.participants} onChange={(p) => set("participants", p)} errors={errors} disabled={!canEdit} />
                        ) : (
                            draft.snapshot.participants.length > 0 && (
                                <div className="grid grid-cols-2 gap-4">
                                    {draft.snapshot.participants.map((p) => (
                                        <Fact key={`${p.role}-${p.card.party.id}`} label={p.roleName}>
                                            {p.card.party.displayName}
                                        </Fact>
                                    ))}
                                </div>
                            )
                        )}
                    </Section>

                    <Section id="asset" title={draft.snapshot.items.length > 1 ? "Предметы лизинга" : "Предмет лизинга"} locked={!editable.has("Items")}>
                        <DraftItems items={draft.snapshot.items} values={form.items} errors={errors} openItem={openItem}
                            active={itemTypeKey} onTypeChange={setItemTypeKey} />
                    </Section>

                    <Section id="terms" title="Финансовые условия" locked={!editable.has("Terms")}>
                        <div className="grid grid-cols-3 gap-4">
                            <Field label="Срок, мес." htmlFor="termMonths" error={errors["terms.termMonths"]} hint="от начала договора">
                                <NumberInput id="termMonths" value={form.termMonths} onValueChange={(v) => set("termMonths", v)} disabled={!editable.has("Terms") || !canEdit} aria-invalid={!!errors["terms.termMonths"]} />
                            </Field>
                            <Field label="Тип графика" htmlFor="scheduleType" error={errors["terms.scheduleType"]}>
                                <SelectField id="scheduleType" value={form.scheduleType} onChange={(selection) => set("scheduleType", selection as ScheduleType)} disabled={!editable.has("Terms") || !canEdit}>
                                    {scheduleTypes.map((t) => (
                                        <option key={t.value} value={t.value}>
                                            {t.label}
                                        </option>
                                    ))}
                                </SelectField>
                            </Field>
                            <Field label="День платежа" htmlFor="paymentDay" error={errors["terms.paymentDay"]}>
                                <NumberInput id="paymentDay" value={form.paymentDay} onValueChange={(v) => set("paymentDay", v)} disabled={!editable.has("Terms") || !canEdit} aria-invalid={!!errors["terms.paymentDay"]} />
                            </Field>
                            <Field label="Выкупная стоимость, %" htmlFor="buyoutPercent" error={errors["terms.buyoutPercent"]}>
                                <NumberInput id="buyoutPercent" value={form.buyoutPercent} onValueChange={(v) => set("buyoutPercent", v)} disabled={!editable.has("Terms") || !canEdit} />
                            </Field>
                            {draft.snapshot.items.map((item, i) => (
                                <Field
                                    key={item.index}
                                    label={`Ставка, % годовых${draft.snapshot.items.length > 1 ? ` · ${item.assetTypeName} ${item.index + 1}` : ""}`}
                                    htmlFor={`rate-${i}`}
                                    error={errors[`items[${item.index}].rate`] ?? (i === 0 ? errors["terms.rates"] : undefined)}
                                >
                                    <NumberInput
                                        id={`rate-${i}`}
                                        value={form.rates[i]}
                                        onValueChange={(v) => set("rates", form.rates.map((r, j) => (j === i ? v : r)))}
                                        disabled={!editable.has("Terms") || !canEdit}
                                    />
                                </Field>
                            ))}
                            <Fact label="Аванс">
                                {formatNumber(draft.snapshot.terms.advancePercent)} % · {formatMoney(draft.schedule.advance)} {draft.snapshot.terms.currency}
                            </Fact>
                        </div>
                        {form.scheduleType === "Seasonal" && (
                            <Field label="Сезонные коэффициенты" error={errors["terms.seasonalCoefficients"]}>
                                <div className="grid grid-cols-12 gap-1.5">
                                    {months.map((m, i) => (
                                        <label key={m} className="flex flex-col gap-1 text-center text-xs text-muted-foreground">
                                            {m}
                                            <NumberInput
                                                aria-label={`Коэффициент, ${m}`}
                                                value={form.seasonal[i]}
                                                onValueChange={(v) => set("seasonal", form.seasonal.map((c, j) => (j === i ? v : c)))}
                                                disabled={!editable.has("Terms") || !canEdit}
                                                className="px-1.5"
                                            />
                                        </label>
                                    ))}
                                </div>
                            </Field>
                        )}
                        {draft.kind === "Restructuring" && (
                            <ManualSchedule draft={draft} value={form.manual} onChange={(m) => set("manual", m)} error={errors["terms.manualPrincipal"]} disabled={!canEdit} />
                        )}
                    </Section>

                    <Section id="dates" title="Даты редакции">
                        <div className="grid grid-cols-3 gap-4">
                            <Field label="Дата подписания" htmlFor="signedOn" error={errors.signedOn} hint="дата на бумаге">
                                <DateInput id="signedOn" value={form.signedOn} onValueChange={(v) => set("signedOn", v)} disabled={!canEdit} aria-invalid={!!errors.signedOn} />
                            </Field>
                            <Field label="Действует с" htmlFor="effectiveFrom" error={errors.effectiveFrom} hint={`не раньше ${formatDate(draft.base.effectiveFrom)}`}>
                                <DateInput id="effectiveFrom" value={form.effectiveFrom} onValueChange={(v) => set("effectiveFrom", v)} disabled={!canEdit} aria-invalid={!!errors.effectiveFrom} />
                            </Field>
                        </div>
                        <Field label={draft.kind === "Termination" ? "Причина расторжения" : "Основание"} htmlFor="basis" error={errors.basis}>
                            <Textarea id="basis" rows={2} value={form.basis} onChange={(e) => set("basis", e.target.value)} disabled={!canEdit} placeholder="Письмо клиента, протокол…" />
                        </Field>
                        {retro && (
                            <div className="flex gap-2.5 bg-zinc-100 px-3.5 py-3 text-[13px] text-zinc-700" data-testid="retro-note">
                                <Info className="mt-0.5 size-4 shrink-0" aria-hidden />
                                Редакция действует задним числом. График пересчитывается с {formatDate(form.effectiveFrom)}, строки до этой даты остаются из редакции {draft.base.number}.
                            </div>
                        )}
                    </Section>

                    {showSchedule && (
                        <SectionPanel id="schedule" className="scroll-mt-4" label="График редакции" title={`График редакции ${draft.number} (версия ${draft.version})`}>
                            <ScheduleLines schedule={draft.schedule} items={draft.snapshot.items.length} seasonalCoefficients={draft.schedule.type === "Seasonal" ? draft.snapshot.terms.seasonalCoefficients : null} />
                        </SectionPanel>
                    )}
                </div>

                <aside className="flex w-[248px] shrink-0 flex-col gap-4 self-start 2xl:w-[300px]">
                    <ChangesCard title={`Сравнение с редакцией ${draft.base.number}`} changes={draft.changes} testId="base-diff" />
                    <Estimate draft={draft} effectiveFrom={draft.effectiveFrom} onOpen={() => {
                        setShowSchedule(true);
                        setTimeout(() => document.getElementById("schedule")?.scrollIntoView({ behavior: "smooth" }), 50);
                    }} />
                    <Versions draft={draft} contractId={contract.id} canEdit={canEdit && !busy} onRollback={(n) => void rollback(n)} />
                </aside>
            </div>

            <div className="aegis-form-actions sticky bottom-0 z-10 flex min-h-14 shrink-0 flex-wrap items-center gap-2 border-t bg-card px-6 py-2.5">
                <span className={cn("size-2 ", dirty ? "bg-amber-500" : "bg-green-600")} aria-hidden />
                <span className="text-[13px] text-zinc-700" data-testid="save-state">
                    {dirty ? "Есть несохранённые изменения" : `Сохранено: версия ${draft.version}`}
                    {errorCount > 0 && ` · ошибок: ${errorCount}`}
                    {!dirty && draft.problems.length > 0 && ` · ${draft.problems[0]}`}
                </span>
                {canEdit && (
                    <div className="ml-auto flex items-center gap-2">
                        <Button variant="ghost" disabled={busy} onClick={() => setDialog("discard")}>
                            Удалить черновик
                        </Button>
                        <Button variant="outline" disabled={!dirty || busy} onClick={() => void save()}>
                            Сохранить черновик
                        </Button>
                        <Button disabled={dirty || busy || draft.problems.length > 0} onClick={() => setDialog("sign")}>
                            Подписать редакцию
                        </Button>
                    </div>
                )}
            </div>

            <Modal
                open={dialog === "sign"} onOpenChange={(o) => !o && setDialog(null)}
                title={<>Подписать редакцию {draft.number}?</>}
                description={<>
                            {draft.kindName}, подписана {formatDate(draft.signedOn)}, действует с {formatDate(draft.effectiveFrom)}.{" "}
                            {draft.kind === "Termination" ? "Договор будет расторгнут." : "Подписанная редакция не меняется."} Изменений: {draft.changes.length}.
                        </>}
                footer={<><Button variant="outline" onClick={() => setDialog(null)}>
                            Отмена
                        </Button>
                        <Button variant={draft.kind === "Termination" ? "destructive" : "default"} disabled={busy} onClick={() => void sign()}>
                            Подписать
                        </Button></>}
            >
            </Modal>
            <Modal
                open={dialog === "discard"} onOpenChange={(o) => !o && setDialog(null)}
                title="Удалить черновик?"
                description={<>Черновик и его {draft.versions.length} верс. уйдут из договора. Подписанные редакции не изменятся.</>}
                footer={<><Button variant="outline" onClick={() => setDialog(null)}>
                            Отмена
                        </Button>
                        <Button variant="destructive" disabled={busy} onClick={() => void discard()}>
                            Удалить
                        </Button></>}
            >
            </Modal>
        </PageBody>
    );
}

function Section({ id, title, locked, children }: { id: string; title: string; locked?: boolean; children: React.ReactNode }) {
    return (
        <SectionPanel id={id} title={title} className="scroll-mt-4" action={locked && (
                    <span className="flex items-center gap-1 text-xs font-normal text-muted-foreground">
                        <Lock className="size-3.5" aria-hidden />
                        этот вид допсоглашения не меняет
                    </span>
                )}>
            {children}
        </SectionPanel>
    );
}

function Fact({ label, children }: { label: string; children: React.ReactNode }) {
    return (
        <div className="flex flex-col gap-1.5 text-sm">
            <span className="text-[13px] text-muted-foreground">{label}</span>
            <span>{children}</span>
        </div>
    );
}

function Participants({
    value,
    onChange,
    errors,
    disabled,
}: {
    value: Form["participants"];
    onChange: (value: Form["participants"]) => void;
    errors: Record<string, string[]>;
    disabled: boolean;
}) {
    return (
        <div className="flex flex-col gap-3" aria-label="Участники">
            {errors.participants && <p className="text-xs text-destructive">{errors.participants.join(" ")}</p>}
            {value.map((p, i) => (
                <div key={i} className="grid grid-cols-[200px_1fr_auto] items-start gap-3">
                    <SelectField aria-label={`Роль участника ${i + 1}`} value={p.role} disabled={disabled} onChange={(selection) => onChange(value.map((x, j) => (j === i ? { ...x, role: selection } : x)))}>
                        {roles.map((r) => (
                            <option key={r.value} value={r.value}>
                                {r.label}
                            </option>
                        ))}
                    </SelectField>
                    <div className="flex flex-col gap-1">
                        <PartyPicker
                            id={`participant-${i}`}
                            label={`Участник ${i + 1}`}
                            value={p.partyId}
                            onChange={(id) => onChange(value.map((x, j) => (j === i ? { ...x, partyId: id } : x)))}
                            fit={p.role === "Agent" ? "Agent" : "Any"}
                            disabled={disabled}
                            invalid={!!errors[`participants[${i}].partyId`]}
                        />
                        {errors[`participants[${i}].partyId`] && <p className="text-xs text-destructive">{errors[`participants[${i}].partyId`].join(" ")}</p>}
                    </div>
                    <Button variant="ghost" size="icon" aria-label={`Убрать участника ${i + 1}`} disabled={disabled} onClick={() => onChange(value.filter((_, j) => j !== i))}>
                        <Trash2 className="size-4" aria-hidden />
                    </Button>
                </div>
            ))}
            <Button variant="outline" size="sm" className="self-start" disabled={disabled} onClick={() => onChange([...value, { role: "Guarantor", partyId: null }])}>
                <Plus className="size-4" aria-hidden />
                Добавить участника
            </Button>
        </div>
    );
}

/** Item replacement: the characteristics as simple controls by type; the server checks them against the item's schema (CHR-4). */
function DraftItems({ items, values, errors, openItem, active, onTypeChange }: {
    items: ItemSnapshot[];
    values: Form["items"];
    errors: Record<string, string[]>;
    openItem: (position: number) => void;
    active?: string;
    onTypeChange: (key: string) => void;
}) {
    const [query, setQuery] = React.useState("");
    const term = query.trim().toLocaleLowerCase();
    const groups = groupItemsByType(items.map((item, position) => ({ item, position })),
        ({ item }) => ({ key: String(item.assetTypeId), name: item.assetTypeName }));
    const group = groups.find((entry) => entry.key === active) ?? groups[0];
    const rows = (group?.items ?? []).map(({ item, position }) => {
        const key = item.characteristics.find((field) => !field.sensitive && /vin|serial/i.test(field.code))?.code;
        const id = key ? String(values[position]?.values[key] ?? item.values[key] ?? "") : "";
        const hasErrors = Object.keys(errors).some((path) => path.startsWith(`items[${item.index}]`) && !path.endsWith(".rate"));
        return { item, position, id, hasErrors };
    }).filter(({ item, id }) => [item.index + 1, item.assetTypeName, id].some((value) => String(value).toLocaleLowerCase().includes(term)));
    return <>
        <ItemTypePicker groups={groups} active={group?.key} onSelect={(key) => { onTypeChange(key); setQuery(""); }} />
        {items.length > 1 && <Input aria-label="Поиск по предметам редакции" placeholder="Номер, вид имущества или идентификатор" value={query} onChange={(event) => setQuery(event.target.value)} />}
        <ul className="max-h-80 overflow-auto border">
            {rows.map(({ item, position, id, hasErrors }) => <li key={item.index} className="border-b last:border-b-0">
                <button type="button" className="flex w-full flex-wrap items-center gap-2 p-2.5 text-left text-sm hover:bg-secondary" onClick={() => openItem(position)}>
                    <span className="font-medium">№ {item.index + 1} · {item.assetTypeName}</span>
                    {id && <span className="font-mono text-xs text-muted-foreground">{id}</span>}
                    {hasErrors && <span className="text-xs text-destructive">Есть ошибки</span>}
                    <span className="ml-auto text-primary">Открыть →</span>
                </button>
            </li>)}
            {rows.length === 0 && <li className="p-3 text-sm text-muted-foreground">Предметы по этому запросу не найдены.</li>}
        </ul>
    </>;
}

function ItemFields({
    item,
    count,
    currency,
    values,
    onChange,
    editable,
    errors,
    onDate,
}: {
    item: ItemSnapshot;
    count: number;
    currency: string;
    values: Record<string, unknown>;
    onChange: (values: Record<string, unknown>) => void;
    editable: boolean;
    errors: Record<string, string[]>;
    onDate: string;
}) {
    const name = count > 1 ? `${item.assetTypeName} ${item.index + 1}` : item.assetTypeName;
    return (
        <div className="flex flex-col gap-3">
            <div className="flex items-baseline justify-between text-sm">
                <span className="font-medium">{name}</span>
                <span className="text-right tabular text-muted-foreground">
                    <span>В графике {formatMoney(item.cost)} {currency}</span>
                    {item.purchasePrice != null && item.purchaseCurrency && <span className="block">
                        Покупка {formatMoney(item.purchasePrice)} {item.purchaseCurrency}
                    </span>}
                </span>
            </div>
            <div className="grid grid-cols-3 gap-4">
                {item.characteristics.map((c) => {
                    const id = `item-${item.index}-${c.code}`;
                    const error = errors[`items[${item.index}].${c.code}`];
                    const label = `${c.name}${c.unit ? `, ${c.unit}` : ""}`;
                    if (!editable || c.type === "MultiDictionary" || c.type === "Money" || c.sensitive) {
                        return (
                            <Fact key={c.code} label={label}>
                                {c.display ?? formatCharacteristic(c.value, c.type, c.code === item.operations?.identifierCharacteristic)}
                            </Fact>
                        );
                    }
                    const value = values[c.code];
                    const set = (v: unknown) => onChange({ ...values, [c.code]: v });
                    return (
                        <Field key={c.code} label={label} htmlFor={id} error={error}>
                            {c.type === "Dictionary" ? (
                                <DictionarySelect id={id} code={c.dictionaryCode!} onDate={onDate} value={(value as string | null) ?? ""} onChange={(v) => set(v || null)} />
                            ) : c.type === "Boolean" ? (
                                <Checkbox id={id} checked={value === true} onCheckedChange={(v) => set(v === true)} />
                            ) : c.type === "Integer" || c.type === "Decimal" ? (
                                <NumberInput id={id} value={(value as number | null) ?? null} onValueChange={set} aria-invalid={!!error} />
                            ) : c.type === "Date" ? (
                                <DateInput id={id} value={(value as string | null) ?? null} onValueChange={set} />
                            ) : (
                                <Input id={id} value={(value as string | null) ?? ""} onChange={(e) => set(e.target.value || null)} aria-invalid={!!error} />
                            )}
                        </Field>
                    );
                })}
            </div>
        </div>
    );
}

function DictionarySelect({ id, code, onDate, value, onChange }: { id: string; code: string; onDate: string; value: string; onChange: (value: string) => void }) {
    const entries = useEntries(code, onDate);
    return (
        <SelectField id={id} value={value} onChange={(selection) => onChange(selection)}>
            <option value="">—</option>
            {entries.data?.map((e) => (
                <option key={e.code} value={e.code}>
                    {e.name}
                </option>
            ))}
        </SelectField>
    );
}

export function ChangesCard({ title, changes, testId, empty = "Изменений нет." }: { title: string; changes: FieldChange[] | undefined; testId?: string; empty?: string }) {
    return (
        <div className="flex flex-col gap-3 border bg-card p-4" data-testid={testId}>
            <h2 className="text-sm font-semibold">{title}</h2>
            {changes === undefined ? (
                <Skeleton className="h-10" />
            ) : changes.length === 0 ? (
                <p className="text-[13px] text-muted-foreground">{empty}</p>
            ) : (
                <ul className="flex flex-col gap-2.5">
                    {changes.map((c) => (
                        <li key={c.path} className="flex flex-col gap-0.5 text-[13px]" data-testid="change">
                            <span className="text-muted-foreground">{c.label}</span>
                            <span className="tabular">
                                <s className="text-zinc-400">{c.old ?? EMPTY}</s> → <b className="font-medium">{c.new ?? EMPTY}</b>
                            </span>
                        </li>
                    ))}
                </ul>
            )}
        </div>
    );
}

/** The preliminary calculation of the design: the first payment on the new terms and what is left to pay. */
function Estimate({ draft, effectiveFrom, onOpen }: { draft: Draft; effectiveFrom: string; onOpen: () => void }) {
    const rest = draft.schedule.lines.filter((l) => l.kind !== "Advance" && l.date >= effectiveFrom);
    const next = rest[0];
    return (
        <div className="flex flex-col gap-2 border bg-card p-4 text-[13px]">
            <h2 className="text-sm font-semibold">Предварительный расчёт</h2>
            <div className="flex flex-wrap justify-between gap-x-2 gap-y-0.5">
                <span className="text-muted-foreground">Первый платёж по редакции</span>
                <span className="mono ml-auto whitespace-nowrap" data-testid="next-payment">
                    {next ? `${formatMoney(next.total)} ${draft.schedule.currency}` : EMPTY}
                </span>
            </div>
            {next && (
                <div className="flex justify-between gap-2">
                    <span className="text-muted-foreground">Дата</span>
                    <span className="tabular">{formatDate(next.date)}</span>
                </div>
            )}
            <div className="flex flex-wrap justify-between gap-x-2 gap-y-0.5">
                <span className="text-muted-foreground">Платежей с {formatDate(effectiveFrom)}</span>
                <span className="mono ml-auto whitespace-nowrap">
                    {rest.length} · {formatMoney(rest.reduce((s, l) => s + l.total, 0))}
                </span>
            </div>
            <button type="button" className="mt-1 self-start font-medium underline-offset-2 hover:underline" onClick={onOpen}>
                Открыть график
            </button>
        </div>
    );
}

/** CTR-6: the versions of the draft, two of them compared, and a rollback that saves an old one as the newest. */
function Versions({ draft, contractId, canEdit, onRollback }: { draft: Draft; contractId: number; canEdit: boolean; onRollback: (version: number) => void }) {
    const latest = draft.version;
    const [from, setFrom] = React.useState(Math.max(latest - 1, 0));
    const [to, setTo] = React.useState(latest);
    React.useEffect(() => {
        setFrom(Math.max(latest - 1, 0));
        setTo(latest);
    }, [latest]);
    const diff = useDraftDiff(contractId, from, to, latest > 1 || from === 0);
    const options = [...draft.versions.map((v) => ({ value: v.number, label: `Версия ${v.number}` })), { value: 0, label: `Редакция ${draft.base.number}` }];

    return (
        <div className="flex flex-col gap-3 border bg-card p-4 text-[13px]" data-testid="versions">
            <h2 className="text-sm font-semibold">Версии черновика</h2>
            <ul className="flex flex-col gap-1.5">
                {draft.versions.map((v) => (
                    <li key={v.number} className="flex items-center gap-2">
                        <span className="grow">
                            <b className="font-medium">Версия {v.number}</b>
                            {v.number === latest && <span className="text-muted-foreground"> · текущая</span>}
                            <span className="block text-xs text-muted-foreground">
                                {formatMoment(v.createdAt)} · {v.createdByName ?? EMPTY}
                                {v.restoredFrom !== null && ` · откат к версии ${v.restoredFrom}`}
                            </span>
                        </span>
                        {v.number !== latest && canEdit && (
                            <Button variant="ghost" size="sm" onClick={() => onRollback(v.number)} aria-label={`Вернуть версию ${v.number}`}>
                                Вернуть
                            </Button>
                        )}
                    </li>
                ))}
            </ul>
            {draft.versions.length > 1 && (
                <div className="flex flex-col gap-2 border-t pt-3">
                    <span className="font-medium">Сравнить</span>
                    <div className="grid grid-cols-2 gap-2">
                        <SelectField dense aria-label="Сравнить с" value={from} onChange={(selection) => setFrom(Number(selection))}>
                            {options.map((o) => (
                                <option key={o.value} value={o.value}>
                                    {o.label}
                                </option>
                            ))}
                        </SelectField>
                        <SelectField dense aria-label="Сравнить версию" value={to} onChange={(selection) => setTo(Number(selection))}>
                            {options.map((o) => (
                                <option key={o.value} value={o.value}>
                                    {o.label}
                                </option>
                            ))}
                        </SelectField>
                    </div>
                    {from === to ? (
                        <p className="text-muted-foreground">Выберите две разные версии.</p>
                    ) : (
                        <ChangesCard title={`${options.find((o) => o.value === from)?.label} → ${options.find((o) => o.value === to)?.label}`} changes={diff.data} testId="versions-diff" empty="Версии совпадают." />
                    )}
                </div>
            )}
        </div>
    );
}

/**
 * SCH-7: an individual schedule. The reimbursement of each payment from the effective date is typed by hand; the
 * total must match what is left to reimburse, to the cent. Income, VAT and balances are recalculated on save.
 */
function ManualSchedule({
    draft,
    value,
    onChange,
    error,
    disabled,
}: {
    draft: Draft;
    value: Record<number, number | null> | null;
    onChange: (value: Record<number, number | null> | null) => void;
    error?: string[];
    disabled: boolean;
}) {
    const lines = draft.schedule.lines.filter((l) => l.kind === "Lease" && l.date >= draft.effectiveFrom);
    const target = Math.round(lines.reduce((s, l) => s + l.principal, 0) * 100);
    const typed = value ? Math.round(lines.reduce((s, l) => s + (value[l.number] ?? 0), 0) * 100) : target;
    const gap = (target - typed) / 100;
    const currency = draft.snapshot.terms.currency;

    return (
        <div className="flex flex-col gap-3 border bg-card p-4" data-testid="manual-schedule">
            <label className="flex items-center gap-2 text-sm font-medium">
                <Checkbox
                    checked={value !== null}
                    disabled={disabled || lines.length === 0}
                    onCheckedChange={(on) => onChange(on ? Object.fromEntries(lines.map((l) => [l.number, l.principal])) : null)}
                    aria-label="Индивидуальный график"
                />
                Индивидуальный график
            </label>
            <p className="text-[13px] text-muted-foreground">
                Возмещение каждого платежа с {formatDate(draft.effectiveFrom)} задаётся вручную. Сумма должна совпасть с остатком к возмещению до копейки, доход и НДС пересчитаются при сохранении. Строки
                по сохранённой версии: после смены срока или даты сначала сохраните черновик.
            </p>
            {value !== null && (
                <>
                    <Table aria-label="Возмещение по платежам">
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-16">№</TableHead>
                                <TableHead className="w-32">Дата</TableHead>
                                <TableHead className="w-44 text-right">Расчётное</TableHead>
                                <TableHead className="w-48">Возмещение, {currency}</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {lines.map((l) => (
                                <TableRow key={l.number}>
                                    <TableCell className="tabular">{l.number}</TableCell>
                                    <TableCell className="tabular">{formatDate(l.date)}</TableCell>
                                    <TableCell className="tabular text-right text-muted-foreground">{formatMoney(l.principal)}</TableCell>
                                    <TableCell className="py-1">
                                        <NumberInput
                                            aria-label={`Возмещение, платёж ${l.number}`}
                                            value={value[l.number] ?? null}
                                            onValueChange={(v) => onChange({ ...value, [l.number]: v })}
                                            disabled={disabled}
                                        />
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                    <div
                        data-testid="manual-total"
                        className={cn("px-3 py-2 text-[13px] tabular", gap === 0 ? "bg-green-50 text-green-900" : "bg-red-50 text-red-800")}
                    >
                        Итого {formatMoney(typed / 100)} из {formatMoney(target / 100)} {currency}
                        {gap === 0 ? " · сходится" : gap > 0 ? ` · осталось распределить ${formatMoney(gap)}` : ` · лишние ${formatMoney(-gap)}`}
                    </div>
                </>
            )}
            {error && (
                <p role="alert" className="text-[13px] text-red-700">
                    {error.join(" ")}
                </p>
            )}
        </div>
    );
}
