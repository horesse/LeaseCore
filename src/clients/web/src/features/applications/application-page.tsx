import { Modal } from "@/components/common/modal";
import * as React from "react";
import { Link, useBlocker, useMatch, useNavigate } from "@tanstack/react-router";
import { useQueryClient } from "@tanstack/react-query";
import { AlertCircle, ArrowLeft, ArrowRight, Check, CircleCheck, Download, Files, Layers3, Paperclip, X } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError, download } from "@/api/client";
import type {
    ApplicationAction,
    ApplicationDocument,
    ApplicationDto as Application,
    ApplicationFileDto as ApplicationFile,
    ContractBatchResult,
    ItemTerms,
    ParticipantRole,
    PartyKind,
    SchedulePreviewDto as SchedulePreview,
} from "@/api/generated/model";
import { applicationCheckBulkItems, getApplicationGetQueryKey, useApplicationGet } from "@/api/generated/origination/origination";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Label } from "@/components/ui/label";
import { Skeleton } from "@/components/ui/skeleton";
import { Textarea } from "@/components/ui/textarea";
import { EditLockBanner, useEditLock } from "@/components/common/edit-lock";
import { ErrorBanner } from "@/components/common/error-banner";
import { FormulaInputs } from "@/components/common/formula-trace";
import { Breadcrumbs } from "@/components/common/page";
import { PageBody, PageHeader, SectionPanel } from "@/components/common/page-header";
import { PartyPicker, type PartyFit } from "@/components/common/party-picker";
import { SchemaForm, type FormValue, type SchemaFormExtensions } from "@/components/schema-form/schema-form";
import { EMPTY, formatDate, formatMoment, formatMoney, formatNumber } from "@/lib/format";
import { cn } from "@/lib/utils";
import { Permissions, useSession } from "@/lib/session";
import { useFormSchema } from "@/features/products/api";
import { StatusBadge } from "./applications-page";
import { DealStrip } from "@/features/deals/deal-strip";
import { fileKindLabels, fileLimits, readIdentifierWorkbook, statusLabels, useApplicationCheck, useApplicationMutations, useSchedulePreview } from "./api";
import { SchedulePreviewSection } from "./schedule-preview";
import { SecurityFields } from "./security-fields";
import { ComplianceBadge, CompliancePanel, useCompliance } from "@/features/parties/compliance";
import { ConcludeDialog } from "@/features/contracts/conclude-dialog";
import { BatchConcludeDialog } from "@/features/contracts/batch-conclude-dialog";
import { contractStatusLabels, useContracts } from "@/features/contracts/api";

type Json = Record<string, unknown>;
type Errors = Record<string, string[]>;
/** The product version's form as the products feature reads it (the API does not describe its shape). */
type FormSchema = NonNullable<ReturnType<typeof useFormSchema>["data"]>;
type FormSchemaSection = FormSchema["ui"]["sections"][number];
const applicationViews = [
    { key: "all", title: "Всё заявление", sections: [] },
    { key: "people", title: "Клиент и участники", sections: ["client", "participants", "extra"] },
    { key: "items", title: "Предметы", sections: ["items"] },
    { key: "terms", title: "Финансирование", sections: ["currency", "terms"] },
    { key: "files", title: "Документы", sections: ["files"] },
] as const;
type ApplicationView = (typeof applicationViews)[number]["key"] | "contracts";

/** The document as the form edits it: no nulls, lists always present. */
function toForm(document: ApplicationDocument): FormValue {
    const clean = JSON.parse(JSON.stringify(document, (_, v) => (v === null ? undefined : v))) as FormValue;
    return { ...clean, items: clean.items ?? [], participants: clean.participants ?? [], files: clean.files ?? [] };
}

/** APP-1–5: the application on its own page (design «E3 · 2. Заявление»). */
export function ApplicationPage({ applicationId }: { applicationId: number }) {
    const application = useApplicationGet(applicationId);
    if (application.error) {
        return (
            <>
                <Breadcrumbs items={[{ label: "Заявления", to: "/applications" }, { label: "Заявление" }]} />
                <div className="p-6">
                    <ErrorBanner error={application.error} />
                </div>
            </>
        );
    }
    if (!application.data) {
        return (
            <div className="flex flex-col gap-3 p-6">
                <Skeleton className="h-8 w-96" />
                <Skeleton className="h-96" />
            </div>
        );
    }
    return <ApplicationEditor application={application.data} />;
}

function ApplicationEditor({ application }: { application: Application }) {
    const toast = useToast();
    const navigate = useNavigate();
    const itemMatch = useMatch({ from: "/applications/$applicationId/items/$itemNumber", shouldThrow: false });
    const itemIndex = itemMatch ? Number(itemMatch.params.itemNumber) - 1 : undefined;
    const path = `/applications/${application.id}`;
    const schema = useFormSchema(application.productVersionId);
    const mutations = useApplicationMutations(application.id);
    const queryClient = useQueryClient();
    const { has, isPartner } = useSession();
    // ORG-20: the server says which steps the caller may take; the page shows only those buttons.
    const can = (action: ApplicationAction) => application.actions.includes(action);
    const isCompliance = has(Permissions.PartyCheck);
    const clientId = application.document.client?.partyId ?? undefined;
    const compliance = useCompliance(clientId, application.status !== "Draft");
    const [complianceOpen, setComplianceOpen] = React.useState(false);
    const [concluding, setConcluding] = React.useState(false);
    const [view, setView] = React.useState<ApplicationView>("all");
    const [itemTypeKey, setItemTypeKey] = React.useState<string>();
    const [itemColumns, setItemColumns] = React.useState<Record<string, string[]>>({});
    const show = (next: ApplicationView) => view === "all" || view === next;
    const openItem = (index: number) => {
        setView("items");
        const item = (value.items as Json[] | undefined)?.[index];
        if (item) setItemTypeKey(String(item.assetTypeId ?? ""));
        void navigate({ to: "/applications/$applicationId/items/$itemNumber",
            params: { applicationId: String(application.id), itemNumber: String(index + 1) } });
    };
    const reveal = (id: string) => {
        const index = /^item(\d+)(?:-|$)/.exec(id)?.[1];
        if (index !== undefined) {
            openItem(Number(index));
            return;
        }
        setView("all");
        requestAnimationFrame(() => focusTarget(id));
    };
    const backToItems = () => {
        setView("items");
        const item = itemIndex !== undefined ? (value.items as Json[] | undefined)?.[itemIndex] : undefined;
        if (item) setItemTypeKey(String(item.assetTypeId ?? ""));
        void navigate({ to: "/applications/$applicationId", params: { applicationId: String(application.id) } });
    };
    const [batch, setBatch] = React.useState<ContractBatchResult>();
    const [contractPage, setContractPage] = React.useState(1);
    const contract = useContracts({ application: application.id, page: contractPage }, application.status === "Contracted" || !!batch);
    React.useEffect(() => {
        if (!batch || application.status === "Contracted") return;
        const key = getApplicationGetQueryKey(application.id);
        const timer = window.setInterval(() => void queryClient.invalidateQueries({ queryKey: key }), 1000);
        const deadline = window.setTimeout(() => window.clearInterval(timer), 15_000);
        return () => { window.clearInterval(timer); window.clearTimeout(deadline); };
    }, [application.id, application.status, batch, queryClient]);
    const mayEdit = can("Edit");
    // APP-7: one editor at a time; the others see who holds the form.
    const { lock, lockedByOther, takeOver } = useEditLock(`/api/applications/${application.id}/lock`, mayEdit);
    const editable = mayEdit && !lockedByOther;

    const [value, setValue] = React.useState<FormValue>(() => toForm(application.document));
    const [baseline, setBaseline] = React.useState(() => JSON.stringify(toForm(application.document)));
    React.useEffect(() => {
        const next = toForm(application.document);
        setValue(next);
        setBaseline(JSON.stringify(next));
    }, [application.id, application.version]);
    const dirty = editable && JSON.stringify(value) !== baseline;

    // APP-4: errors appear after an attempt to submit and follow every save until they are fixed.
    const [errors, setErrors] = React.useState<Errors | null>(null);
    const check = useApplicationCheck(application.id, application.status === "Contracted" ? undefined : application.version);
    React.useEffect(() => {
        if (errors !== null && check.data) setErrors(check.data.errors);
    }, [check.data]);

    const [uploaded, setUploaded] = React.useState<ApplicationFile[]>([]);
    const files = [...application.files, ...uploaded.filter((u) => !application.files.some((f) => f.id === u.id))];

    useBlocker({
        shouldBlockFn: ({ next }) => dirty && next.pathname !== path && !next.pathname.startsWith(`${path}/items/`)
            && !window.confirm("В заявлении есть несохранённые изменения. Уйти со страницы?"),
        enableBeforeUnload: () => dirty,
    });

    const [actionError, setActionError] = React.useState<unknown>(null);
    const [dialog, setDialog] = React.useState<"reject" | "withdraw" | null>(null);
    const busy = mutations.save.isPending || mutations.submit.isPending || mutations.approve.isPending || mutations.reject.isPending || mutations.withdraw.isPending;
    const conflict = actionError instanceof ApiError && actionError.status === 409;

    const save = async (): Promise<Application | null> => {
        setActionError(null);
        try {
            const saved = await mutations.save.mutateAsync({ version: application.version, document: value as ApplicationDocument });
            return saved;
        } catch (e) {
            setActionError(e);
            return null;
        }
    };

    const submit = async () => {
        let version = application.version;
        if (dirty) {
            const saved = await save();
            if (!saved) return;
            version = saved.version;
        }
        setActionError(null);
        try {
            await mutations.submit.mutateAsync({ version });
            setErrors(null);
            toast.success("Заявление передано на рассмотрение");
        } catch (e) {
            if (e instanceof ApiError && e.status === 422 && e.problem.errors) {
                setErrors(e.problem.errors);
                document.getElementById("application-errors")?.scrollIntoView({ block: "start" });
            } else {
                setActionError(e);
            }
        }
    };

    const act = async (name: "approve" | "reject" | "withdraw", comment?: string) => {
        setActionError(null);
        try {
            await mutations[name].mutateAsync({ version: application.version, comment });
            setDialog(null);
            toast.success(name === "approve" ? "Заявление одобрено" : name === "reject" ? "Заявление отклонено" : "Заявление отозвано");
        } catch (e) {
            setActionError(e);
            setDialog(null);
        }
    };

    // APP-6: the schedule of the form as it is on the screen; «stale» once the form changes after the calculation.
    const scheduleQuery = useSchedulePreview(application.id);
    const [preview, setPreview] = React.useState<{ data: SchedulePreview; basis: string } | null>(null);
    const [scheduleError, setScheduleError] = React.useState<unknown>(null);
    const showSchedule = async () => {
        setScheduleError(null);
        const basis = JSON.stringify(value);
        try {
            const data = await scheduleQuery.mutateAsync(value as ApplicationDocument);
            setPreview({ data, basis });
        } catch (e) {
            setPreview(null);
            setScheduleError(e);
        }
        requestAnimationFrame(() => document.getElementById("schedule-preview")?.scrollIntoView({ block: "start", behavior: "smooth" }));
    };

    const reload = async () => {
        setActionError(null);
        await queryClient.invalidateQueries({ queryKey: getApplicationGetQueryKey(application.id) });
    };

    const extensions: SchemaFormExtensions = {
        readIdentifierWorkbook: (file) => readIdentifierWorkbook(application.id, file),
        validateBulkItems: async (items, targets) => {
            const result = await applicationCheckBulkItems(application.id, {
                document: { ...value, items } as ApplicationDocument,
                targets,
            });
            return result.errors;
        },
        itemTypeView: { active: itemTypeKey, onChange: setItemTypeKey, columnsByType: itemColumns, onColumnsChange: setItemColumns },
        renderParty: ({ id, field, value: party, onChange, disabled, invalid, item }) => {
            if (field.key === "supplierId" && value.leaseback)
                return <span id={id} className="py-2 text-sm">Клиент по возвратному лизингу</span>;
            const fit: PartyFit =
                field.key === "supplierId" ? "Supplier" : id.startsWith("client") ? "Client" : (item?.role as ParticipantRole | undefined) === "Agent" ? "Agent" : "Any";
            return (
                <PartyPicker
                    id={id}
                    label={field.title}
                    fit={fit}
                    kinds={id.startsWith("client") ? (field.clientTypes as PartyKind[] | undefined) : undefined}
                    value={typeof party === "number" ? party : null}
                    onChange={(v) => onChange(v ?? undefined)}
                    disabled={disabled}
                    invalid={invalid}
                />
            );
        },
        renderSection: (section) =>
            section.key === "files" ? (
                <FilesSection
                    links={(value.files as { fileId: number; name?: string }[]) ?? []}
                    files={files}
                    editable={editable}
                    uploading={mutations.upload.isPending}
                    canMarkInternal={!isPartner}
                    onUpload={async (file, internal) => {
                        const result = await mutations.upload.mutateAsync({ file, internal });
                        setUploaded((list) => [...list, result]);
                        setValue((v) => ({ ...v, files: [...((v.files as Json[]) ?? []), { fileId: result.id, name: result.name }] }));
                    }}
                    onRemove={(fileId) => setValue((v) => ({ ...v, files: ((v.files as { fileId: number }[]) ?? []).filter((f) => f.fileId !== fileId) }))}
                    onDownload={(file) => void download(`/api/applications/${application.id}/files/${file.id}`, file.name).catch((e) => setActionError(e))}
                />
            ) : undefined,
    };

    const sections = schema.data ? [...schema.data.ui.sections].sort((a, b) => a.order - b.order) : [];
    const objectCount = (value.items as Json[] | undefined)?.length ?? 0;
    const contractCount = contract.data?.total ?? batch?.contracts.length ?? 0;
    const multi = (application.document.items?.length ?? 0) > 1;
    const errorCount = errors ? Object.values(errors).reduce((n, m) => n + m.length, 0) : 0;
    const changeForm = (next: FormValue) => {
        const previous = value as ApplicationDocument;
        const document = next as ApplicationDocument;
        if (itemIndex !== undefined && document.items?.[itemIndex]) {
            setItemTypeKey(String(document.items[itemIndex].assetTypeId ?? ""));
        }
        if (!previous.leaseback?.valuations || !previous.items || !document.items || previous.items === document.items) return setValue(next);
        const before = previous.items;
        const after = document.items;
        const valuations = previous.leaseback.valuations.flatMap((entry) => {
            const prior = before[entry.itemIndex];
            const index = after.length < before.length ? after.indexOf(prior) : entry.itemIndex;
            return index >= 0 && prior?.assetTypeId === after[index]?.assetTypeId ? [{ ...entry, itemIndex: index }] : [];
        });
        setValue({ ...next, leaseback: { ...previous.leaseback, valuations } });
    };

    if (itemIndex !== undefined) {
        const item = (value.items as Json[] | undefined)?.[itemIndex];
        const type = schema.data?.ui.assetTypes.find((entry) => entry.id === item?.assetTypeId);
        const invalid = !Number.isSafeInteger(itemIndex) || itemIndex < 0 || !item;
        return <PageBody className="min-h-full">
            <PageHeader crumbs={[{ label: "Заявления", to: "/applications" }, { label: application.number }, { label: "Предметы" }]}
                title={invalid ? "Предмет не найден" : `Предмет ${itemIndex + 1} из ${objectCount}`}
                actions={<Button variant="outline" onClick={backToItems}><ArrowLeft />К списку предметов</Button>}>
                {type?.name ?? (invalid ? "Откройте актуальный список предметов заявления." : "Новый предмет лизинга")}
            </PageHeader>
            <ErrorBanner error={schema.error ?? actionError} />
            <EditLockBanner lock={lock} onTakeOver={() => void takeOver()} />
            {!invalid && <div className="flex min-w-0 flex-col gap-4">
                {schema.data ? <SchemaForm schema={schema.data} value={value} onChange={changeForm} errors={errors ?? undefined}
                    disabled={!editable} extensions={extensions} date={application.date} visibleSections={["items"]} itemIndex={itemIndex} /> : <Skeleton className="h-52" />}
                <div className="flex flex-wrap items-center justify-between gap-2 border bg-card p-3">
                    <div className="flex gap-2">
                        <Button variant="outline" disabled={itemIndex === 0} onClick={() => openItem(itemIndex - 1)}>Предыдущий</Button>
                        <Button variant="outline" disabled={itemIndex >= objectCount - 1} onClick={() => openItem(itemIndex + 1)}>Следующий</Button>
                    </div>
                    <div className="flex flex-wrap items-center gap-2">
                        {dirty && <span className="text-xs text-muted-foreground">Есть несохранённые изменения</span>}
                        {editable && <Button variant="outline" disabled={!dirty || busy} onClick={() => void save().then((result) => result && toast.success("Черновик сохранён"))}>Сохранить</Button>}
                        <Button onClick={backToItems}>{editable ? "Готово" : "К списку"}</Button>
                    </div>
                </div>
            </div>}
        </PageBody>;
    }

    return (
        <PageBody className="min-h-full pb-0">
            <PageHeader crumbs={[{ label: "Заявления", to: "/applications" }, { label: application.number }]}
                title={<>Заявление <span className="mono">{application.number}</span></>}>
                <div className="flex flex-wrap items-center gap-2 pt-1">
                    <StatusBadge status={application.status} />
                    {compliance.data && <ComplianceBadge status={compliance.data.status} />}
                    {!isPartner && application.status !== "Draft" && <Link to="/credit/applications/$applicationId"
                        params={{ applicationId: String(application.id) }} className="text-primary hover:underline">Кредитное досье</Link>}
                </div>
                <div className="mt-1 text-[13px] text-muted-foreground">
                    {application.clientName ?? "Клиент не выбран"} · {application.productName},{" "}
                    <b className="font-medium text-zinc-700">версия {application.productVersionNumber}</b> (действовала на дату заявления {formatDate(application.date)})
                    {contractCount === 1 && contract.data?.items[0] && (
                        <>
                            {" "}
                            ·{" "}
                            <Link
                                to="/contracts/$contractId"
                                params={{ contractId: String(contract.data.items[0].id) }}
                                className="text-foreground underline"
                                data-testid="contract-link"
                            >
                                договор <span className="font-mono">{contract.data.items[0].number}</span>
                            </Link>
                        </>
                    )}
                    {contractCount > 1 && <a className="ml-2 font-medium text-primary underline" href="#section-contracts">Договоры · {contractCount}</a>}
                </div>
            </PageHeader>

            {view === "all" && <div className="flex flex-col gap-3">
                <Stepper application={application} />
                <DealStrip applicationId={application.id} />

                <NextStep
                    application={application}
                    openErrors={check.data?.errors ?? null}
                    describe={(path) => (schema.data ? describePath(path, schema.data, value).label : path)}
                    onFirst={(path) => schema.data && reveal(describePath(path, schema.data, value).target)}
                    complianceApproved={compliance.data?.status === "Approved"}
                    contract={contractCount === 1 ? contract.data?.items[0] : undefined}
                    contractCount={contractCount}
                />
            </div>}

            <nav aria-label="Разделы заявления" className="sticky top-0 z-[3] flex flex-wrap items-center gap-x-1 gap-y-1 border bg-card px-2 py-1 text-[13px] shadow-sm">
                    {applicationViews.filter((entry) => entry.key === "all" || entry.sections.some((key) => sections.some((section) => section.key === key))).map((s) => {
                        const known = errors ?? check.data?.errors;
                        const count = known ? s.sections.reduce((sum, key) => sum + countErrors(known, key), 0) : 0;
                        return (
                            <button key={s.key} type="button" aria-pressed={view === s.key} onClick={() => setView(s.key)}
                                className={cn("flex min-h-9 items-center gap-1.5 rounded px-2.5 py-1.5 font-medium hover:bg-secondary",
                                    view === s.key ? "bg-blue-50 text-blue-800" : "text-zinc-700")}>
                                {s.key === "items" && <Layers3 className="size-4 text-primary" aria-hidden />}
                                {s.title}
                                {s.key === "items" && objectCount > 0 && <span className="rounded bg-blue-50 px-1.5 font-mono text-xs text-blue-800">{objectCount}</span>}
                                {count > 0 && <span className="rounded bg-red-50 px-1.5 text-xs text-red-800" aria-label={pluralErrors(count)}>{count}</span>}
                            </button>
                        );
                    })}
                    {contractCount > 0 && <button type="button" aria-pressed={view === "contracts"} onClick={() => setView("contracts")}
                        className={cn("flex min-h-9 items-center gap-1.5 rounded px-2.5 py-1.5 font-medium text-primary hover:bg-secondary", view === "contracts" && "bg-blue-50")}><Files className="size-4" />Договоры {contractCount}</button>}
            </nav>

            <div className="flex grow flex-col items-start gap-4 lg:flex-row">
                <div className="flex w-full min-w-0 grow flex-col gap-4">
                    {contractCount > 0 && show("contracts") && <SectionPanel id="section-contracts" title={`Договоры по заявлению · ${contractCount}`} className="scroll-mt-14">
                        <ErrorBanner error={contract.error} />
                        {contract.data?.items.map((entry) => <div key={entry.id} className="grid grid-cols-[minmax(0,1.3fr)_minmax(0,1fr)_auto] items-center gap-3 border-b py-2 text-[13px]">
                            <Link className="font-mono font-medium text-primary hover:underline" to="/contracts/$contractId" params={{ contractId: String(entry.id) }}>{entry.number}</Link>
                            <span>{contractStatusLabels[entry.status]} · {formatMoney(entry.financed)} {entry.currency}</span>
                            <Link className="text-primary hover:underline" to="/contracts/$contractId" params={{ contractId: String(entry.id) }} search={{ tab: "schedule" }}>График →</Link>
                        </div>)}
                        {!contract.data && batch?.contracts.map((entry) => <Link key={entry.id} className="font-mono text-primary hover:underline"
                            to="/contracts/$contractId" params={{ contractId: String(entry.id) }} search={{ tab: "schedule" }}>{entry.number} →</Link>)}
                        {contract.data && contractCount > contract.data.pageSize && <div className="flex items-center justify-end gap-2">
                            <Button size="sm" variant="outline" disabled={contractPage <= 1} onClick={() => setContractPage(contractPage - 1)}>Назад</Button>
                            <span className="text-xs">{contractPage} / {Math.ceil(contractCount / contract.data.pageSize)}</span>
                            <Button size="sm" variant="outline" disabled={contractPage * contract.data.pageSize >= contractCount} onClick={() => setContractPage(contractPage + 1)}>Далее</Button>
                        </div>}
                    </SectionPanel>}
                    {conflict ? (
                        <div role="alert" className="flex items-center gap-3 border border-amber-200 bg-amber-50 px-4 py-3 text-[13px] text-amber-900">
                            <AlertCircle className="size-4 shrink-0" aria-hidden />
                            <span className="grow">{(actionError as ApiError).summary}</span>
                            <Button variant="outline" size="sm" onClick={() => void reload()}>
                                Загрузить актуальную версию
                            </Button>
                        </div>
                    ) : (
                        <ErrorBanner error={actionError ?? schema.error} />
                    )}
                    {errors && errorCount > 0 && schema.data && (
                        <div id="application-errors" role="alert" className="flex scroll-mt-4 gap-3 border border-red-200 bg-red-50 px-4 py-3 text-red-800">
                            <AlertCircle className="mt-0.5 size-4 shrink-0" aria-hidden />
                            <div className="flex flex-col gap-1.5 text-[13px]">
                                <span className="text-sm font-medium">Нельзя передать на рассмотрение: {pluralErrors(errorCount)}</span>
                                {Object.entries(errors).flatMap(([path, messages]) => {
                                    const place = describePath(path, schema.data!, value);
                                    return messages.map((message) => (
                                        <a
                                            key={`${path}-${message}`}
                                            href={`#${place.target}`}
                                            className="underline"
                                            onClick={(e) => {
                                                e.preventDefault();
                                                reveal(place.target);
                                            }}
                                        >
                                            {place.label}: {message}
                                        </a>
                                    ));
                                })}
                            </div>
                        </div>
                    )}
                    <EditLockBanner lock={lock} onTakeOver={() => void takeOver()} />
                    {application.status === "Draft" && !mayEdit && (
                        <p className="text-[13px] text-muted-foreground">Черновик правит менеджер сделки. У вас доступ только на чтение.</p>
                    )}
                    {view !== "contracts" && (!schema.data ? (
                        <Skeleton className="h-96" />
                    ) : (
                        <SchemaForm schema={schema.data} value={value} onChange={changeForm} errors={errors ?? undefined} disabled={!editable} extensions={extensions} date={application.date}
                            onOpenItem={openItem} visibleSections={view === "all" ? undefined : applicationViews.find((entry) => entry.key === view)?.sections} />
                    ))}
                    {show("terms") && schema.data && !isPartner && has(Permissions.PartyPii) &&
                        <SecurityFields value={value} onChange={setValue} disabled={!editable} errors={errors} date={application.date}
                            allowLeaseback={schema.data.ui.leaseback !== false} allowCollateral={schema.data.ui.collateral !== false} />}
                    {scheduleError !== null && schema.data && (
                        <ScheduleErrors id="schedule-preview" error={scheduleError} schema={schema.data} value={value}
                            onClose={() => setScheduleError(null)} onReveal={reveal} />
                    )}
                </div>

                {(view === "all" || view === "terms") && <aside className="flex w-full shrink-0 flex-col gap-4 self-start lg:w-[250px] 2xl:w-[280px]">
                    <Estimate
                        preview={preview?.basis === JSON.stringify(value) ? preview.data : null}
                        value={value}
                        terms={check.data?.terms ?? null}
                        agentFeePercent={check.data?.agentFeePercent ?? 0}
                        dirty={dirty}
                        calculating={scheduleQuery.isPending}
                        onShowSchedule={() => void showSchedule()}
                    />
                    <History application={application} />
                </aside>}
            </div>

            {preview && (
                <div>
                    <SchedulePreviewSection
                        preview={preview.data}
                        stale={JSON.stringify(value) !== preview.basis}
                        busy={scheduleQuery.isPending}
                        onRefresh={() => void showSchedule()}
                        onClose={() => setPreview(null)}
                    />
                </div>
            )}

            <div className="aegis-form-actions sticky bottom-0 z-10 flex min-h-14 shrink-0 flex-wrap items-center gap-2 border-t bg-card px-6 py-2.5">
                <span className="text-[13px] text-muted-foreground" data-testid="save-state">
                    {dirty
                        ? "Есть несохранённые изменения"
                        : `Сохранено ${formatMoment(application.updatedAt)}${application.status === "Draft" ? " · черновик можно сохранить неполным" : ""}`}
                </span>
                <div className="ml-auto flex items-center gap-2">
                    {can("Withdraw") && !batch && (
                        <Button variant="ghost" disabled={busy} onClick={() => setDialog("withdraw")}>
                            Отозвать
                        </Button>
                    )}
                    {editable && can("Submit") && (
                        <>
                            <Button variant="outline" disabled={!dirty || busy} onClick={() => void save().then((s) => s && toast.success("Черновик сохранён"))}>
                                Сохранить
                            </Button>
                            <Button disabled={busy} onClick={() => void submit()}>
                                {value.leaseback ? "Отправить на комитет" : "Передать на рассмотрение"}
                            </Button>
                        </>
                    )}
                    {isCompliance && clientId !== undefined && ["UnderReview", "Approved"].includes(application.status) && (
                        <Button variant="outline" onClick={() => setComplianceOpen(true)}>
                            Комплаенс-проверка
                        </Button>
                    )}
                    {can("Conclude") && !batch && (
                        <Button disabled={busy} onClick={() => setConcluding(true)}>
                            {multi ? "Оформить договоры" : "Заключить договор"}
                        </Button>
                    )}
                    {can("Reject") && !can("Approve") && (
                        <span className="text-[13px] text-muted-foreground" data-testid="approval-hint">
                            Вы готовили заявление, его одобряет другой менеджер
                        </span>
                    )}
                    {can("Reject") && (
                        <Button variant="outline" disabled={busy} onClick={() => setDialog("reject")}>
                            Отклонить
                        </Button>
                    )}
                    {can("Approve") && (
                        <Button disabled={busy} onClick={() => void act("approve")}>
                            Одобрить
                        </Button>
                    )}
                </div>
            </div>

            {clientId !== undefined && (
                <CompliancePanel partyId={clientId} partyName={application.clientName ?? "Клиент"} open={complianceOpen} onOpenChange={setComplianceOpen} />
            )}
            {multi ? concluding && <BatchConcludeDialog application={application} onClose={() => {
                setConcluding(false);
                if (batch) setView("contracts");
            }} onSigned={setBatch} />
                : can("Conclude") && <ConcludeDialog application={application} open={concluding} onOpenChange={setConcluding} />}
            <ReasonDialog
                open={dialog === "reject"}
                title={`Отклонить заявление ${application.number}?`}
                description="Отклонённое заявление не редактируется. Причина попадёт в историю заявления."
                confirm="Отклонить"
                required
                busy={busy}
                onCancel={() => setDialog(null)}
                onConfirm={(reason) => void act("reject", reason)}
            />
            <ReasonDialog
                open={dialog === "withdraw"}
                title={`Отозвать заявление ${application.number}?`}
                description="Клиент отказался от заявки. Отозванное заявление не редактируется и не может стать договором."
                confirm="Отозвать"
                busy={busy}
                onCancel={() => setDialog(null)}
                onConfirm={(reason) => void act("withdraw", reason)}
            />
        </PageBody>
    );
}

const steps: { status: Application["status"]; label: string }[] = [
    { status: "Draft", label: "Черновик" },
    { status: "UnderReview", label: "На рассмотрении" },
    { status: "Approved", label: "Одобрено" },
    { status: "Contracted", label: "Договор" },
];

/** APP-5: where the application is on its way to a contract. Rejected and withdrawn ones leave the way. */
function Stepper({ application }: { application: Application }) {
    if (application.status === "Rejected" || application.status === "Withdrawn") {
        const last = application.history[application.history.length - 1];
        return (
            <div className="border bg-card px-4 py-3 text-[13px] text-muted-foreground">
                {statusLabels[application.status]} {formatMoment(last?.at)}
                {last?.comment && <div className="text-zinc-700">«{last.comment}»</div>}
            </div>
        );
    }
    const current = steps.findIndex((s) => s.status === application.status);
    const reached = (status: Application["status"]) => [...application.history].reverse().find((h) => h.status === status)?.at;
    return (
        <ol aria-label="Статус заявления" className="flex flex-wrap items-center gap-y-2 border bg-card px-4 py-2.5 text-xs text-muted-foreground">
            {steps.map((s, i) => {
                const at = i <= current ? reached(s.status) : undefined;
                return (
                    <React.Fragment key={s.status}>
                        {i > 0 && <li aria-hidden className={cn("mx-3 h-px w-6", i <= current ? "bg-primary" : "bg-zinc-300")} />}
                        <li className={cn("flex items-center gap-2", i === current && "font-medium text-foreground")} aria-current={i === current ? "step" : undefined}>
                            <span
                                className={cn(
                                    "flex size-[26px] items-center justify-center border-[1.5px] border-zinc-200 bg-background text-xs font-semibold text-zinc-400",
                                    i < current && "border-zinc-900 text-zinc-900",
                                    i === current && "border-selected bg-selected text-white",
                                )}
                            >
                                {i < current ? <Check className="size-3.5" strokeWidth={3} /> : i + 1}
                            </span>
                            <span className="flex flex-col">
                                {s.label}
                                {at && <span className="mono text-[11px] font-normal text-muted-foreground">{formatDate(at.slice(0, 10))}</span>}
                            </span>
                        </li>
                    </React.Fragment>
                );
            })}
        </ol>
    );
}

/** The summary beside the form: sums from the entered values, the rate from the product (FRM-6). Nothing is saved. */
function Estimate({
    preview,
    value,
    terms,
    agentFeePercent,
    dirty,
    calculating,
    onShowSchedule,
}: {
    preview: SchedulePreview | null;
    value: FormValue;
    terms: ItemTerms[] | null;
    agentFeePercent: number;
    dirty: boolean;
    calculating: boolean;
    onShowSchedule: () => void;
}) {
    const items = (value.items as Json[] | undefined) ?? [];
    const termsValue = (value.terms as Json | undefined) ?? {};
    const currency = typeof termsValue.currency === "string" ? termsValue.currency : "";
    const prices = items.flatMap((item) => typeof item.cost === "number" ? [{
        currency: typeof item.purchaseCurrency === "string" ? item.purchaseCurrency : currency,
        net: item.cost - (typeof item.manufacturerSubsidy === "number" ? item.manufacturerSubsidy : 0),
        rate: typeof item.purchaseExchangeRate === "number" ? item.purchaseExchangeRate : undefined,
    }] : []);
    const mixed = prices.some((price) => price.currency !== currency);
    const converted = currency ? prices.map((price) => price.currency === currency ? price.net
        : !dirty && price.rate !== undefined ? Math.round(price.net * price.rate * 100) / 100 : null) : [];
    const knownCost = currency && converted.every((price) => price !== null)
        ? converted.reduce<number>((sum, price) => sum + (price ?? 0), 0) : null;
    const cost = preview?.schedule.cost ?? knownCost ?? 0;
    const advancePercent = typeof termsValue.advancePercent === "number" ? termsValue.advancePercent : null;
    const advance = preview?.schedule.advance ?? (advancePercent === null || knownCost === null
        ? null : converted.reduce<number>((sum, price) => sum + Math.round((price ?? 0) * advancePercent) / 100, 0));
    const rates = [...new Set((terms ?? []).map((t) => t.rate.value).filter((r): r is number => r !== null))];
    const minAdvance = Math.max(...(terms ?? []).map((t) => t.minAdvance.value ?? 0), 0);
    const hasAgent = ((value.participants as Json[] | undefined) ?? []).some((p) => p.role === "Agent");
    const row = (label: string, text: string) => (
        <div className="flex justify-between gap-2">
            <span className="text-muted-foreground">{label}</span>
            <span className="tabular text-right">{text}</span>
        </div>
    );
    const payments = (preview?.schedule.lines ?? []).filter((l) => l.kind !== "Advance");
    const monthly = payments.length ? Math.round((payments.reduce((sum, l) => sum + l.total, 0) / payments.length) * 100) / 100 : null;
    const peak = Math.max(...payments.map((l) => l.total), 0);
    return (
        <SectionPanel title="Сделка в цифрах" label="Предварительный расчёт" className="text-[13px]"
            action={currency && <span className="mono text-xs text-muted-foreground">{currency}</span>}>
            <div className="flex flex-col gap-0.5">
                <span className="text-xs text-muted-foreground">{monthly !== null ? "Платёж в месяц, в среднем" : "Финансирование"}</span>
                <span className="mono text-[17px] leading-tight font-medium" data-testid="estimate-headline">
                    {monthly !== null ? `≈ ${formatMoney(monthly)}` : advance === null || cost === 0 ? EMPTY : formatMoney(cost - advance)}
                </span>
            </div>
            {payments.length > 0 && (
                <div role="img" aria-label="Платежи по месяцам" className="flex h-12 items-end gap-px">
                    {payments.slice(0, 36).map((l) => (
                        <span
                            key={l.number}
                            className={cn("grow ", l.total > monthly! * 1.15 ? "bg-blue-500" : "bg-blue-200")}
                            style={{ height: `${Math.max(8, (l.total / peak) * 100)}%` }}
                            title={`${formatDate(l.date)}: ${formatMoney(l.total)}`}
                        />
                    ))}
                </div>
            )}
            <div className="mt-1 flex flex-col gap-2 border-t pt-3">
                {row("Стоимость в валюте графика", cost > 0 ? formatMoney(cost) : EMPTY)}
                {row("Аванс", advance === null || cost === 0 ? EMPTY : formatMoney(advance))}
                {row("Финансирование", advance === null || cost === 0 ? EMPTY : formatMoney(cost - advance))}
                {row("Ставка по продукту", rates.length === 0 ? EMPTY : rates.map((r) => `${formatNumber(r)} %`).join(", "))}
                {minAdvance > 0 && row("Минимальный аванс", `${formatNumber(minAdvance)} %`)}
                {agentFeePercent > 0 &&
                    hasAgent &&
                    advance !== null &&
                    cost > 0 &&
                    row(`Агенту, ${formatNumber(agentFeePercent)} %`, formatMoney(Math.round((cost - advance) * agentFeePercent) / 100))}
                {preview && row("Проценты за срок", formatMoney(preview.schedule.totals.income))}
            </div>
            <Trace terms={terms} />
            {mixed && !preview && knownCost === null && <span className="text-xs text-muted-foreground">График пересчитает стоимость по курсам НСИ на дату заявления.</span>}
            <Button variant="outline" size="sm" className="mt-1" disabled={calculating} onClick={onShowSchedule}>
                {calculating ? "Считаю…" : "Показать график"}
            </Button>
            <span className="text-xs text-muted-foreground">
                {dirty
                    ? "Ставка в панели пересчитается после сохранения, график считается по форме как есть."
                    : "Расчёт не сохраняется, график строится при заключении договора."}
            </span>
        </SectionPanel>
    );
}

/** FRM-9: which formula gave the rate, advance and commission of each item, and from which values. */
function Trace({ terms }: { terms: ItemTerms[] | null }) {
    const lines = (terms ?? []).flatMap((t) =>
        (
            [
                ["Ставка", t.rate],
                ["Мин. аванс", t.minAdvance],
                ["Комиссия", t.commission],
            ] as const
        )
            .filter(([, f]) => f.expression !== null)
            .map(([label, f]) => ({ key: `${t.index}-${f.code}`, label: (terms ?? []).length > 1 ? `${label}, предмет ${t.index + 1}` : label, formula: f })),
    );
    if (lines.length === 0) return null;
    return (
        <details className="border bg-zinc-50/60 px-2.5 py-1.5">
            <summary className="cursor-pointer text-xs text-muted-foreground">Как посчитано</summary>
            <div className="mt-2 flex flex-col gap-3" aria-label="Трассировка формул">
                {lines.map(({ key, label, formula }) => (
                    <div key={key} className="flex flex-col gap-1">
                        <div className="flex justify-between gap-2 text-xs">
                            <span className="font-medium">{label}</span>
                            <span className="tabular">{formula.value === null ? EMPTY : `${formatNumber(formula.value)} %`}</span>
                        </div>
                        <code className="break-all text-[11px] text-zinc-600">{formula.expression}</code>
                        <FormulaInputs inputs={formula.inputs} />
                        {formula.error && <span className="text-[11px] text-destructive">{formula.error}</span>}
                    </div>
                ))}
            </div>
        </details>
    );
}

/** APP-6: why the schedule could not be built, with links to the fields like the submission errors (APP-4). */
function ScheduleErrors({ id, error, schema, value, onClose, onReveal }: {
    id: string; error: unknown; schema: FormSchema; value: FormValue; onClose: () => void; onReveal: (id: string) => void;
}) {
    const fields = error instanceof ApiError && error.status === 422 ? error.problem.errors : undefined;
    if (!fields) {
        return (
            <div id={id} className="scroll-mt-4">
                <ErrorBanner error={error} />
            </div>
        );
    }
    return (
        <div id={id} role="alert" className="flex scroll-mt-4 gap-3 border border-red-200 bg-red-50 px-4 py-3 text-red-800">
            <AlertCircle className="mt-0.5 size-4 shrink-0" aria-hidden />
            <div className="flex grow flex-col gap-1.5 text-[13px]">
                <span className="text-sm font-medium">{(error as ApiError).summary}</span>
                {Object.entries(fields).flatMap(([path, messages]) => {
                    const place = describePath(path, schema, value);
                    return messages.map((message) => (
                        <a
                            key={`${path}-${message}`}
                            href={`#${place.target}`}
                            className="underline"
                            onClick={(e) => {
                                e.preventDefault();
                                onReveal(place.target);
                            }}
                        >
                            {place.label}: {message}
                        </a>
                    ));
                })}
            </div>
            <Button variant="ghost" size="icon" aria-label="Скрыть" onClick={onClose}>
                <X />
            </Button>
        </div>
    );
}

function History({ application }: { application: Application }) {
    return (
        <SectionPanel title="История" className="text-[13px]">
            <ol className="flex flex-col gap-2.5" data-testid="application-history">
                {[...application.history].reverse().map((h, i) => (
                    <li key={i} className="flex gap-2.5">
                        <span aria-hidden className={cn("mt-1.5 size-[7px] shrink-0 ", i === 0 ? "bg-zinc-900" : "bg-zinc-300")} />
                        <div className="flex flex-col gap-0.5">
                            <span className="font-medium">{statusLabels[h.status]}</span>
                            <span className="text-xs text-muted-foreground">
                                {formatMoment(h.at)}
                                {h.byName ? ` · ${h.byName}` : ""}
                            </span>
                            {h.comment && <span className="text-xs text-zinc-700">«{h.comment}»</span>}
                        </div>
                    </li>
                ))}
            </ol>
        </SectionPanel>
    );
}

/** CMN-2: files are uploaded one by one; the application links them on save (APP-3). */
function FilesSection({
    links,
    files,
    editable,
    uploading,
    canMarkInternal,
    onUpload,
    onRemove,
    onDownload,
}: {
    links: { fileId: number; name?: string }[];
    files: ApplicationFile[];
    editable: boolean;
    uploading: boolean;
    canMarkInternal: boolean;
    onUpload: (file: File, internal: boolean) => Promise<void>;
    onRemove: (fileId: number) => void;
    onDownload: (file: ApplicationFile) => void;
}) {
    const input = React.useRef<HTMLInputElement>(null);
    const [error, setError] = React.useState<unknown>(null);
    const [internal, setInternal] = React.useState(false);
    return (
        <div className="flex flex-col gap-3">
            {links.length === 0 && <p className="text-[13px] text-muted-foreground">Файлов нет</p>}
            {links.length > 0 && (
                <ul className="flex flex-col divide-y border" aria-label="Файлы заявления">
                    {links.map((link) => {
                        const file = files.find((f) => f.id === link.fileId);
                        return (
                            <li key={link.fileId} className="flex h-10 items-center gap-3 px-3 text-[13px]">
                                <Paperclip className="size-4 shrink-0 text-muted-foreground" aria-hidden />
                                <span className="min-w-0 grow truncate">{file?.name ?? link.name}</span>
                                {file?.internal && (
                                    <Badge variant="outline" title="Партнёры не видят этот файл">
                                        внутренний
                                    </Badge>
                                )}
                                {file && (
                                    <span className="shrink-0 text-xs text-muted-foreground">
                                        {fileKindLabels[file.kind]} · {formatSize(file.size)}
                                    </span>
                                )}
                                {file && (
                                    <Button variant="ghost" size="icon" aria-label={`Скачать ${file.name}`} onClick={() => onDownload(file)}>
                                        <Download />
                                    </Button>
                                )}
                                {editable && (
                                    <Button variant="ghost" size="icon" aria-label={`Убрать файл ${file?.name ?? link.name}`} onClick={() => onRemove(link.fileId)}>
                                        <X />
                                    </Button>
                                )}
                            </li>
                        );
                    })}
                </ul>
            )}
            {editable && (
                <div className="flex items-center gap-3">
                    <input
                        ref={input}
                        type="file"
                        aria-label="Файл для загрузки"
                        className="hidden"
                        accept={fileLimits.accept}
                        onChange={(e) => {
                            const file = e.target.files?.[0];
                            e.target.value = "";
                            if (!file) return;
                            setError(null);
                            onUpload(file, canMarkInternal && internal).catch(setError);
                        }}
                    />
                    <Button variant="outline" size="sm" disabled={uploading} onClick={() => input.current?.click()}>
                        {uploading ? "Загружаю…" : "Загрузить файл"}
                    </Button>
                    {canMarkInternal && (
                        <label className="flex items-center gap-2 text-[13px]" title="Партнёры не видят внутренние файлы">
                            <Checkbox checked={internal} onCheckedChange={(v) => setInternal(v === true)} />
                            Внутренний
                        </label>
                    )}
                    <span className="text-xs text-muted-foreground">
                        pdf, jpg, png, docx, xlsx · до {fileLimits.maxFileMb} МБ, не больше {fileLimits.maxFiles} файлов и {fileLimits.maxTotalMb} МБ на заявление
                    </span>
                </div>
            )}
            <ErrorBanner error={error} />
        </div>
    );
}

function ReasonDialog({
    open,
    title,
    description,
    confirm,
    required,
    busy,
    onCancel,
    onConfirm,
}: {
    open: boolean;
    title: string;
    description: string;
    confirm: string;
    required?: boolean;
    busy: boolean;
    onCancel: () => void;
    onConfirm: (reason: string) => void;
}) {
    const [reason, setReason] = React.useState("");
    React.useEffect(() => setReason(""), [open]);
    return (
        <Modal
            open={open} onOpenChange={(o) => !o && onCancel()}
            title={title}
            description={description}
            footer={<><Button variant="outline" onClick={onCancel}>
                        Отмена
                    </Button>
                    <Button variant={required ? "destructive" : "default"} disabled={busy || (required && reason.trim() === "")} onClick={() => onConfirm(reason.trim())}>
                        {confirm}
                    </Button></>}
        >
                <div className="flex flex-col gap-2">
                    <Label htmlFor="status-reason">{required ? "Причина" : "Причина (необязательно)"}</Label>
                    <Textarea id="status-reason" value={reason} onChange={(e) => setReason(e.target.value)} />
                </div>
        </Modal>
    );
}

function countErrors(errors: Errors, section: string): number {
    return Object.entries(errors)
        .filter(([path]) => path === section || path.startsWith(`${section}.`) || path.startsWith(`${section}[`))
        .reduce((n, [, m]) => n + m.length, 0);
}

function pluralErrors(n: number): string {
    const mod10 = n % 10;
    const mod100 = n % 100;
    const word = mod10 === 1 && mod100 !== 11 ? "ошибка" : mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14) ? "ошибки" : "ошибок";
    return `${n} ${word}`;
}

function formatSize(bytes: number): string {
    return bytes >= 1024 * 1024 ? `${formatNumber(Math.round((bytes / 1024 / 1024) * 10) / 10)} МБ` : `${formatNumber(Math.max(1, Math.round(bytes / 1024)))} КБ`;
}

function focusTarget(id: string) {
    const element = document.getElementById(id);
    element?.scrollIntoView({ block: "center" });
    if (element instanceof HTMLInputElement || element instanceof HTMLSelectElement || element instanceof HTMLTextAreaElement || element instanceof HTMLButtonElement) {
        element.focus();
    }
}

const fieldTitles: Record<string, string> = { assetTypeId: "Вид имущества", cost: "Стоимость покупки", purchaseCurrency: "Валюта покупки", supplierId: "Поставщик", role: "Роль", partyId: "Лицо" };
const supplierKey: Record<string, string> = { assetTypeId: "type", cost: "cost", purchaseCurrency: "purchaseCurrency", supplierId: "supplier" };

/** «Предметы › Предмет 2 · Трактор › Цвет» and the element to jump to, for an error path of the server (APP-4). */
function describePath(path: string, schema: FormSchema, value: FormValue): { label: string; target: string } {
    const section = (key: string): FormSchemaSection | undefined => schema.ui.sections.find((s) => s.key === key);
    const title = (key: string) => section(key)?.title ?? key;

    const item = /^items\[(\d+)\](?:\.(\w+))?(?:\.(\w+))?$/.exec(path);
    if (item) {
        const index = Number(item[1]);
        const typeId = ((value.items as Json[] | undefined)?.[index]?.assetTypeId as number | undefined) ?? null;
        const type = schema.ui.assetTypes.find((t) => t.id === typeId);
        const head = `${title("items")} › Предмет ${index + 1}${type ? ` · ${type.name}` : ""}`;
        const [, , field, code] = item;
        if (!field) return { label: head, target: `item${index}` };
        if (field === "characteristics" && code) {
            const f = type?.fields.find((x) => x.key === code);
            return { label: `${head} › ${f?.title ?? code}`, target: `item${index}-${code}` };
        }
        return { label: `${head} › ${fieldTitles[field] ?? field}`, target: `item${index}-${supplierKey[field] ?? field}` };
    }

    const participant = /^participants\[(\d+)\]\.(\w+)$/.exec(path);
    if (participant) {
        const [, index, field] = participant;
        return { label: `${title("participants")} › Участник ${Number(index) + 1} › ${fieldTitles[field] ?? field}`, target: `participants${index}-${field}` };
    }

    const dotted = /^(\w+)\.(\w+)$/.exec(path);
    if (dotted) {
        const [, key, field] = dotted;
        if (key === "client") return { label: title("client"), target: "client-partyId" };
        if (key === "terms" && field === "amount") return { label: `${title("terms")} › Сумма финансирования`, target: "section-terms" };
        const f = section(key)?.fields.find((x) => x.key === field);
        return { label: `${title(key)} › ${f?.title ?? field}`, target: f ? `${key}-${field}` : `section-${key}` };
    }

    return { label: title(path), target: `section-${path}` };
}

/** The one thing the application waits for now (вне ТЗ): who acts and what is missing, above the form. */
function NextStep({
    application,
    openErrors,
    describe,
    onFirst,
    complianceApproved,
    contract,
    contractCount,
}: {
    application: Application;
    openErrors: Errors | null;
    describe: (path: string) => string;
    onFirst: (path: string) => void;
    complianceApproved: boolean;
    contract?: { id: number; number: string };
    contractCount: number;
}) {
    const tones = {
        todo: "border-amber-200 bg-amber-50 text-amber-950 [&_[data-icon]]:bg-amber-100 [&_[data-icon]]:text-amber-700",
        next: "border-blue-200 bg-blue-50 text-blue-950 [&_[data-icon]]:bg-blue-100 [&_[data-icon]]:text-blue-700",
        done: "border-green-200 bg-green-50 text-green-950 [&_[data-icon]]:bg-green-100 [&_[data-icon]]:text-green-700",
        closed: "border-zinc-200 bg-zinc-50 text-zinc-800 [&_[data-icon]]:bg-zinc-100 [&_[data-icon]]:text-zinc-500",
    };
    const open = openErrors ? Object.entries(openErrors).flatMap(([path, messages]) => messages.map((m) => ({ path, message: m }))) : [];
    let tone: keyof typeof tones;
    let title: string;
    let text: React.ReactNode;
    let first: string | null = null;
    switch (application.status) {
        case "Draft":
            tone = open.length ? "todo" : "next";
            title = "Следующий шаг: передать на рассмотрение";
            text = open.length
                ? `Осталось исправить ${pluralErrors(open.length)}: ${open
                      .slice(0, 2)
                      .map((e) => `${describe(e.path)}: ${e.message.replace(/\.$/, "")}`)
                      .join("; ")}${open.length > 2 ? "; …" : ""}`
                : openErrors
                  ? "Проверка продукта пройдена, заявление можно передавать."
                  : "Заполните разделы и передайте заявление на рассмотрение.";
            first = open[0]?.path ?? null;
            break;
        case "UnderReview":
            tone = "next";
            title = "Ждёт решения по заявлению";
            text = complianceApproved ? "Комплаенс клиента одобрен. Заявление можно одобрить или отклонить." : "Параллельно нужна комплаенс-проверка клиента: без неё договор не заключить.";
            break;
        case "Approved":
            tone = complianceApproved ? "next" : "todo";
            title = (application.document.items?.length ?? 0) > 1 ? "Можно оформить договоры" : "Следующий шаг: заключить договор";
            text = complianceApproved ? "Заявление одобрено, комплаенс клиента пройден." : "Сначала нужен одобренный комплаенс клиента.";
            break;
        case "Contracted":
            tone = "done";
            title = contractCount > 1 ? `Договоров оформлено: ${contractCount}` : "Договор заключён";
            text = contractCount > 1 ? <a href="#section-contracts" className="underline">К договорам и графикам</a> : contract ? (
                <>
                    Дальше работа идёт в договоре{" "}
                    <Link to="/contracts/$contractId" params={{ contractId: String(contract.id) }} className="font-mono underline">
                        {contract.number}
                    </Link>
                    .
                </>
            ) : (
                "Дальше работа идёт в договоре."
            );
            break;
        default:
            tone = "closed";
            title = application.status === "Rejected" ? "Заявление отклонено" : "Заявление отозвано";
            text = "Договором оно уже не станет. Для новой сделки создайте новое заявление.";
    }
    return (
        <section aria-label="Следующий шаг" data-testid="next-step" className={cn("flex items-center gap-3.5 border px-4 py-3", tones[tone])}>
            <span data-icon aria-hidden className="flex size-8 shrink-0 items-center justify-center">
                {tone === "done" ? <CircleCheck className="size-[18px]" /> : <ArrowRight className="size-[18px]" />}
            </span>
            <div className="flex grow flex-col gap-0.5">
                <span className="text-sm font-semibold">{title}</span>
                <span className="text-[13px] opacity-85">{text}</span>
            </div>
            {first && (
                <Button variant="outline" size="sm" className="bg-background" onClick={() => onFirst(first)}>
                    Перейти к первому
                </Button>
            )}
        </section>
    );
}
