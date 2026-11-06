import { useMutation } from "@tanstack/react-query";
import { upload } from "@/api/client";
import { useInvalidate } from "@/api/query";
import {
    getTemplateUploadFileUrl,
    letterCheckSmtp,
    subscriptionPreview,
    templatePreview,
    useLetterList,
    useLetterOverview,
    useLetterResend,
    useLetterSaveSettings,
    useLetterSendTest,
    useLetterSendQueue,
    useSubscriptionBindToProduct,
    useSubscriptionCatalog,
    useSubscriptionCreate,
    useSubscriptionDelete,
    useSubscriptionGet,
    useSubscriptionSendTest,
    useSubscriptionSetEnabled,
    useSubscriptionUpdate,
    useSubscriptionUpdateForProduct,
    useTemplateCreate,
    useTemplateDelete,
    useTemplateDeleteFile,
    useTemplateGet,
    useTemplateSendToSelf,
    useTemplateUpdate,
} from "@/api/generated/informing/informing";
import type {
    AttachmentKind,
    DeliveryMode,
    EventDto,
    FileDto,
    InformingEvent,
    LetterStatus,
    PreviewRequest,
    SubscriptionDto,
    SubscriptionRequest,
    TemplatePreviewRequest,
} from "@/api/generated/model";

export type { InformingEvent, LetterStatus } from "@/api/generated/model";

/** The operators the condition builder offers; the API takes the operator as a string. */
export type ConditionOp = "eq" | "ne" | "gt" | "ge" | "lt" | "le";

/** The subscription editor's form: the request with its lists always present. */
export type SubscriptionForm = SubscriptionRequest & Pick<SubscriptionDto, "productIds" | "conditions" | "attachments">;

export const statusLabels: Record<LetterStatus, string> = {
    Queued: "В очереди",
    Sent: "Доставлено",
    Skipped: "Отменено",
    Failed: "Не доставлено",
};

export const modeLabels: Record<DeliveryMode, string> = { Urgent: "Срочно", Batch: "Пакетом" };

export const attachmentLabels: Record<AttachmentKind, string> = {
    Contract: "Договор",
    SupplementaryAgreement: "Допсоглашение",
    Schedule: "График платежей",
    ReconciliationAct: "Акт сверки",
    File: "Файл",
};

export const opLabels: Record<string, string> = { eq: "равно", ne: "не равно", gt: "больше", ge: "не меньше", lt: "меньше", le: "не больше" } satisfies Record<ConditionOp, string>;

/** «За 1 день до срока платежа», «в день окончания договора», «через 3 дня после срока платежа». */
export function describeWhen(definition: EventDto | undefined, offsetDays: number, workingDaysOnly = false): string {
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

/** The events, their fields and the formula functions; they change only with a release. */
export function useCatalog() {
    return useSubscriptionCatalog({ query: { staleTime: Infinity } });
}

/** One subscription; waits for the id. */
export function useSubscription(id: number | undefined) {
    return useSubscriptionGet(id ?? 0, { query: { enabled: id !== undefined } });
}

export function useSubscriptionMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/informing") };
    return {
        create: useSubscriptionCreate({ mutation }),
        update: useSubscriptionUpdate({ mutation }),
        remove: useSubscriptionDelete({ mutation }),
        /** Design I1: the switch in the row. */
        setEnabled: useSubscriptionSetEnabled({ mutation }),
        /** A read by POST: the subscription as it stands in the form, checked on a contract. */
        preview: useMutation({ mutationFn: (body: PreviewRequest) => subscriptionPreview(body) }),
        test: useSubscriptionSendTest(),
    };
}

export function useProductSubscriptionMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/informing") };
    return { toggle: useSubscriptionUpdateForProduct({ mutation }), bind: useSubscriptionBindToProduct({ mutation }) };
}

/** One template; waits for the id. */
export function useTemplate(id: number | undefined) {
    return useTemplateGet(id ?? 0, { query: { enabled: id !== undefined } });
}

export function useTemplateMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/informing") };
    return {
        create: useTemplateCreate({ mutation }),
        update: useTemplateUpdate({ mutation }),
        remove: useTemplateDelete({ mutation }),
        /** Design I4, «Отправить себе». */
        sendToSelf: useTemplateSendToSelf(),
    };
}

/** Design I4: the letter as the client sees it, with a real contract's data; a read by POST, so a mutation. */
export function useTemplatePreview() {
    return useMutation({ mutationFn: (body: TemplatePreviewRequest) => templatePreview(body) });
}

/** Design I0. */
export function useOverview(days: number) {
    return useLetterOverview({ days }, { query: { refetchInterval: 30_000 } });
}

export function useFileMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/informing/files") };
    return {
        upload: useMutation({ mutationFn: (file: File) => upload<FileDto>(getTemplateUploadFileUrl(), file), ...mutation }),
        remove: useTemplateDeleteFile({ mutation }),
    };
}

export interface LettersSearch {
    status?: LetterStatus;
    awaitingEmail?: boolean;
    subscription?: number;
    event?: InformingEvent;
    q?: string;
    page?: number;
    /** Design I5: the period, yyyy-MM-dd; the last 30 days when not set. */
    from?: string;
    to?: string;
    /** Design I6: the letter open in the modal. */
    letter?: number;
}

/** The journal of letters; refreshed every 10 seconds while some are queued. */
export function useLetters(search: LettersSearch & { contractId?: number }, size = 50) {
    const params = {
        status: search.status || undefined,
        awaitingEmail: search.awaitingEmail || undefined,
        subscriptionId: search.subscription || undefined,
        contractId: search.contractId || undefined,
        event: search.event || undefined,
        q: search.q || undefined,
        from: search.from || undefined,
        to: search.to || undefined,
        page: search.page ?? 1,
        size,
    };
    return useLetterList(params, { query: { refetchInterval: (query) => ((query.state.data?.counts.Queued ?? 0) > 0 ? 10_000 : false) } });
}

export function useLetterMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/informing") };
    return { resend: useLetterResend({ mutation }), sendQueue: useLetterSendQueue({ mutation }) };
}

export function useSettingsMutations() {
    const invalidate = useInvalidate();
    return {
        save: useLetterSaveSettings({ mutation: { onSuccess: () => invalidate("/api/informing") } }),
        /** A read by POST: whether the SMTP server answers. */
        check: useMutation({ mutationFn: () => letterCheckSmtp() }),
        /** Design I7 «Отправить тестовое письмо». */
        test: useLetterSendTest(),
    };
}
