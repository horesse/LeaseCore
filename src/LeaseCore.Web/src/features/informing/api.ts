import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { del, get, post, put, upload } from "@/api/client";

export type InformingEvent = "ContractConcluded" | "RevisionSigned" | "ContractStatusChanged" | "PaymentReceived" | "AccountWentOverdue" | "PaymentDue" | "ContractEnds";
export type EventTiming = "Instant" | "Dated";
export type DeliveryMode = "Urgent" | "Batch";
export type FormulaType = "Decimal" | "Boolean" | "String" | "Date";
export type AttachmentKind = "Contract" | "SupplementaryAgreement" | "Schedule" | "ReconciliationAct" | "File";
export type AttachmentFormat = "Docx" | "Pdf";
export type LetterStatus = "Queued" | "Sent" | "Skipped" | "Failed";
export type ConditionOp = "eq" | "ne" | "gt" | "ge" | "lt" | "le";

export interface FieldOption {
    code: string;
    name: string;
}

export interface EventField {
    name: string;
    type: FormulaType;
    label: string;
    group: string;
    options: FieldOption[] | null;
}

export interface ConditionRow {
    field: string;
    op: ConditionOp;
    value: string;
}

export interface EventDefinition {
    event: InformingEvent;
    name: string;
    description: string;
    timing: EventTiming;
    dateLabel: string | null;
    fields: EventField[];
    defaultConditions: ConditionRow[];
}

export interface Catalog {
    events: EventDefinition[];
    functions: string[];
}

export interface Summary {
    subscriptions: number;
    enabled: number;
    queued: number;
    waitingBatch: number;
    sentToday: number;
    failed: number;
    nextBatchAt: string | null;
}

export interface AttachmentSpec {
    kind: AttachmentKind;
    format: AttachmentFormat;
    fileId: number | null;
}

export interface SubscriptionRow {
    id: number;
    name: string;
    event: InformingEvent;
    eventName: string;
    enabled: boolean;
    offsetDays: number;
    workingDaysOnly: boolean;
    mode: DeliveryMode;
    productIds: number[];
    excludedProductIds: number[];
    condition: string;
    templateId: number;
    templateName: string | null;
    attachments: number;
    repeatEveryDays: number | null;
    repeatTimes: number | null;
    sent: number;
    lastSentAt: string | null;
    updatedAt: string;
    updatedByName: string | null;
}

export interface SubscriptionInput {
    name: string;
    event: InformingEvent;
    enabled: boolean;
    offsetDays: number;
    workingDaysOnly: boolean;
    mode: DeliveryMode;
    productIds: number[];
    conditions: ConditionRow[];
    formula: string | null;
    templateId: number;
    attachments: AttachmentSpec[];
    repeatEveryDays: number | null;
    repeatTimes: number | null;
    version: number;
}

export interface Subscription extends Omit<SubscriptionInput, "version"> {
    id: number;
    excludedProductIds: number[];
    condition: string;
    createdAt: string;
    updatedAt: string;
    updatedByName: string | null;
    version: number;
}

export interface PreviewValue {
    name: string;
    label: string;
    value: string;
}

export interface Preview {
    contractId: number;
    contractNumber: string;
    clientName: string;
    coversProduct: boolean;
    occurrence: string | null;
    condition: string;
    formula: string | null;
    holds: boolean | null;
    error: string | null;
    recipient: string | null;
    subject: string | null;
    body: string | null;
    attachments: string[];
    values: PreviewValue[];
    problem: string | null;
}

export interface ProductSubscription {
    id: number;
    name: string;
    event: InformingEvent;
    eventName: string;
    offsetDays: number;
    mode: DeliveryMode;
    enabled: boolean;
    forAllProducts: boolean;
    enabledForProduct: boolean;
    templateName: string | null;
}

export interface TemplateRow {
    id: number;
    name: string;
    subject: string;
    tags: string[];
    usedBy: number;
    updatedAt: string;
    updatedByName: string | null;
}

export interface Template {
    id: number;
    name: string;
    subject: string;
    body: string;
    tags: string[];
    usedBy: { id: number; name: string; event: InformingEvent }[];
    updatedAt: string;
    updatedByName: string | null;
}

export interface TemplateInput {
    name: string;
    subject: string;
    body: string;
}

export interface AttachmentFile {
    id: number;
    name: string;
    size: number;
    contentType: string;
    uploadedAt: string;
    uploadedByName: string | null;
    usedBy: number;
}

export interface LetterRow {
    id: number;
    status: LetterStatus;
    event: InformingEvent;
    subscriptionId: number;
    subscriptionName: string;
    contractId: number;
    contractNumber: string;
    clientName: string;
    recipient: string | null;
    subject: string | null;
    mode: DeliveryMode;
    repeat: number;
    eventDate: string;
    sendAt: string;
    sentAt: string | null;
    attempts: number;
    reason: string | null;
    files: number;
    createdAt: string;
    /** Skipped for want of an e-mail: goes again when the client gets one. */
    awaitingEmail: boolean;
}

export interface LetterPage {
    items: LetterRow[];
    total: number;
    /** By status, and `AwaitingEmail`: the skipped letters that wait for the client's e-mail. */
    counts: Partial<Record<LetterStatus | "AwaitingEmail", number>>;
}

export interface Letter {
    id: number;
    status: LetterStatus;
    event: InformingEvent;
    eventName: string;
    occurrenceKey: string;
    subscriptionId: number;
    subscriptionName: string;
    contractId: number;
    contractNumber: string;
    clientId: number;
    clientName: string;
    recipient: string | null;
    subject: string | null;
    body: string | null;
    mode: DeliveryMode;
    repeat: number;
    eventDate: string;
    sendAt: string;
    composedAt: string | null;
    sentAt: string | null;
    attempts: number;
    nextAttemptAt: string | null;
    reason: string | null;
    files: { index: number; name: string; size: number; contentType: string }[];
    history: { at: string; text: string }[];
    createdAt: string;
    awaitingEmail: boolean;
}

export interface Settings {
    batchTimes: string[];
    timeZone: string;
    skipDaysOff: boolean;
    senderName: string;
    senderAddress: string;
    replyTo: string | null;
    maxAttempts: number;
    retryMinutes: number;
    maxAttachmentsMb: number;
    retentionMonths: number;
    awaitEmailDays: number;
    smtpServer: string | null;
    updatedAt: string;
    updatedByName: string | null;
}

export type SettingsInput = Omit<Settings, "smtpServer" | "updatedAt" | "updatedByName">;

export const statusLabels: Record<LetterStatus, string> = {
    Queued: "В очереди",
    Sent: "Отправлено",
    Skipped: "Пропущено",
    Failed: "Ошибка",
};

export const modeLabels: Record<DeliveryMode, string> = { Urgent: "Срочно", Batch: "Пакетом" };

export const attachmentLabels: Record<AttachmentKind, string> = {
    Contract: "Договор",
    SupplementaryAgreement: "Допсоглашение",
    Schedule: "График платежей",
    ReconciliationAct: "Акт сверки",
    File: "Файл",
};

export const opLabels: Record<ConditionOp, string> = { eq: "равно", ne: "не равно", gt: "больше", ge: "не меньше", lt: "меньше", le: "не больше" };

/** «За 1 день до срока платежа», «в день окончания договора», «через 3 дня после срока платежа». */
export function describeWhen(definition: EventDefinition | undefined, offsetDays: number, workingDaysOnly = false): string {
    if (!definition) return "";
    if (definition.timing === "Instant") return "Сразу при событии";
    const days = Math.abs(offsetDays);
    const unit = plural(days, "день", "дня", "дней");
    const base = offsetDays === 0 ? `В день ${definition.dateLabel}` : offsetDays < 0 ? `За ${days} ${unit} до ${definition.dateLabel}` : `Через ${days} ${unit} после ${definition.dateLabel}`;
    return workingDaysOnly ? `${base}, в рабочий день` : base;
}

export function plural(n: number, one: string, few: string, many: string): string {
    const mod10 = n % 10;
    const mod100 = n % 100;
    if (mod10 === 1 && mod100 !== 11) return one;
    if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return few;
    return many;
}

export function useCatalog() {
    return useQuery({ queryKey: ["informing", "catalog"], queryFn: () => get<Catalog>("/api/informing/catalog"), staleTime: Infinity });
}

export function useSummary() {
    return useQuery({ queryKey: ["informing", "summary"], queryFn: () => get<Summary>("/api/informing/summary") });
}

export function useSubscriptions() {
    return useQuery({ queryKey: ["informing", "subscriptions"], queryFn: () => get<SubscriptionRow[]>("/api/informing/subscriptions") });
}

export function useSubscription(id: number | undefined) {
    return useQuery({
        queryKey: ["informing", "subscriptions", id],
        queryFn: () => get<Subscription>(`/api/informing/subscriptions/${id}`),
        enabled: id !== undefined,
    });
}

export function useSubscriptionMutations() {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["informing"] });
    return {
        create: useMutation({ mutationFn: (body: SubscriptionInput) => post<Subscription>("/api/informing/subscriptions", body), onSuccess: invalidate }),
        update: useMutation({
            mutationFn: ({ id, ...body }: SubscriptionInput & { id: number }) => put<Subscription>(`/api/informing/subscriptions/${id}`, body),
            onSuccess: invalidate,
        }),
        remove: useMutation({ mutationFn: (id: number) => del<void>(`/api/informing/subscriptions/${id}`), onSuccess: invalidate }),
        preview: useMutation({
            mutationFn: (body: { subscription: SubscriptionInput; contract: string }) => post<Preview>("/api/informing/subscriptions/preview", body),
        }),
        test: useMutation({
            mutationFn: (body: { subscription: SubscriptionInput; contract: string; email: string }) => post<void>("/api/informing/subscriptions/test", body),
        }),
    };
}

export function useProductSubscriptions(productId: number) {
    return useQuery({
        queryKey: ["informing", "products", productId],
        queryFn: () => get<ProductSubscription[]>(`/api/informing/products/${productId}/subscriptions`),
    });
}

export function useProductSubscriptionMutations(productId: number) {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["informing"] });
    return {
        toggle: useMutation({
            mutationFn: ({ id, enabled }: { id: number; enabled: boolean }) => put<void>(`/api/informing/products/${productId}/subscriptions/${id}`, { enabled }),
            onSuccess: invalidate,
        }),
        bind: useMutation({ mutationFn: (id: number) => post<void>(`/api/informing/products/${productId}/subscriptions/${id}/bind`), onSuccess: invalidate }),
    };
}

export function useTemplates() {
    return useQuery({ queryKey: ["informing", "templates"], queryFn: () => get<TemplateRow[]>("/api/informing/templates") });
}

export function useTemplate(id: number | undefined) {
    return useQuery({
        queryKey: ["informing", "templates", id],
        queryFn: () => get<Template>(`/api/informing/templates/${id}`),
        enabled: id !== undefined,
    });
}

export function useTemplateMutations() {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["informing"] });
    return {
        create: useMutation({ mutationFn: (body: TemplateInput) => post<Template>("/api/informing/templates", body), onSuccess: invalidate }),
        update: useMutation({
            mutationFn: ({ id, ...body }: TemplateInput & { id: number }) => put<Template>(`/api/informing/templates/${id}`, body),
            onSuccess: invalidate,
        }),
        remove: useMutation({ mutationFn: (id: number) => del<void>(`/api/informing/templates/${id}`), onSuccess: invalidate }),
    };
}

export function useFiles() {
    return useQuery({ queryKey: ["informing", "files"], queryFn: () => get<AttachmentFile[]>("/api/informing/files") });
}

export function useFileMutations() {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["informing", "files"] });
    return {
        upload: useMutation({ mutationFn: (file: File) => upload<AttachmentFile>("/api/informing/files", file), onSuccess: invalidate }),
        remove: useMutation({ mutationFn: (id: number) => del<void>(`/api/informing/files/${id}`), onSuccess: invalidate }),
    };
}

export interface LettersSearch {
    status?: LetterStatus;
    awaitingEmail?: boolean;
    subscription?: number;
    event?: InformingEvent;
    q?: string;
    page?: number;
}

export function useLetters(search: LettersSearch & { contractId?: number }, size = 50) {
    const params = new URLSearchParams();
    if (search.status) params.set("status", search.status);
    if (search.awaitingEmail) params.set("awaitingEmail", "true");
    if (search.subscription) params.set("subscriptionId", String(search.subscription));
    if (search.contractId) params.set("contractId", String(search.contractId));
    if (search.event) params.set("event", search.event);
    if (search.q) params.set("q", search.q);
    params.set("page", String(search.page ?? 1));
    params.set("size", String(size));
    return useQuery({
        queryKey: ["informing", "letters", Object.fromEntries(params)],
        queryFn: () => get<LetterPage>(`/api/informing/letters?${params}`),
        refetchInterval: (query) => ((query.state.data?.counts.Queued ?? 0) > 0 ? 10_000 : false),
    });
}

export function useLetter(id: number) {
    return useQuery({ queryKey: ["informing", "letters", "one", id], queryFn: () => get<Letter>(`/api/informing/letters/${id}`) });
}

export function useLetterMutations() {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["informing"] });
    return {
        resend: useMutation({ mutationFn: (id: number) => post<void>(`/api/informing/letters/${id}/resend`), onSuccess: invalidate }),
        sendQueue: useMutation({ mutationFn: () => post<{ released: number }>("/api/informing/queue/send"), onSuccess: invalidate }),
    };
}

export function useSettings() {
    return useQuery({ queryKey: ["informing", "settings"], queryFn: () => get<Settings>("/api/informing/settings") });
}

export function useSettingsMutations() {
    const client = useQueryClient();
    return {
        save: useMutation({
            mutationFn: (body: SettingsInput) => put<Settings>("/api/informing/settings", body),
            onSuccess: () => client.invalidateQueries({ queryKey: ["informing"] }),
        }),
        check: useMutation({ mutationFn: () => post<{ ok: boolean; server: string | null; message: string }>("/api/informing/settings/smtp-check") }),
    };
}
