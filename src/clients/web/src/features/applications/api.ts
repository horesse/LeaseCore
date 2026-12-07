import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { download, upload } from "@/api/client";
import {
    applicationApprove,
    applicationCheck,
    applicationReject,
    applicationSchedule,
    applicationSubmit,
    applicationUpdate,
    applicationWithdraw,
    getApplicationExportXlsxUrl,
    getApplicationGetQueryKey,
    useApplicationCreate,
    useApplicationList,
    useApplicationStages as useApplicationStageCounts,
} from "@/api/generated/origination/origination";
import type {
    ApplicationDocument,
    ApplicationDto,
    ApplicationExportXlsxParams,
    ApplicationFileDto,
    ApplicationStatus,
    FileKind,
    ParticipantRole,
    XlsxImportSheet,
} from "@/api/generated/model";
import { apiKey, useInvalidate } from "@/api/query";
import { REGISTER_PAGE_SIZE } from "@/components/common/pagination";

export const statusLabels: Record<ApplicationStatus, string> = {
    Draft: "Черновик",
    UnderReview: "На рассмотрении",
    Approved: "Одобрено",
    Rejected: "Отклонено",
    Contracted: "Договор заключён",
    Withdrawn: "Отозвано клиентом",
    Expired: "Одобрение истекло",
};

export const participantRoleLabels: Record<NonNullable<ParticipantRole>, string> = { Guarantor: "Поручитель", CoLessee: "Солизингополучатель", Agent: "Агент" };

export const fileKindLabels: Record<FileKind, string> = { Pdf: "PDF", Jpeg: "JPG", Png: "PNG", Docx: "DOCX", Xlsx: "XLSX" };

/** Section 5 limits, repeated for the hint; the server enforces them. */
export const fileLimits = { maxFileMb: 20, maxFiles: 20, maxTotalMb: 100, accept: ".pdf,.jpg,.jpeg,.png,.docx,.xlsx" };

export type ApplicationSort = "number" | "date" | "client" | "product" | "cost" | "status";

/**
 * The register's stage cards (вне ТЗ). No stage means the applications without a contract yet
 * (draft, under review, approved); "closed" is rejected, withdrawn and expired together.
 */
export type ApplicationStage = "all" | "closed" | "Draft" | "UnderReview" | "Approved" | "Contracted";

export const applicationStages: ApplicationStage[] = ["all", "closed", "Draft", "UnderReview", "Approved", "Contracted"];

export interface ApplicationsFilter {
    number?: string;
    client?: string;
    product?: number;
    stage?: ApplicationStage;
    /** SRC-1: newest first when not given. */
    sort?: ApplicationSort;
    asc?: boolean;
    page?: number;
    size?: number;
}

/** The register's filters and order as the API reads them, without the page. */
function applicationParams(filter: ApplicationsFilter): ApplicationExportXlsxParams {
    return {
        number: filter.number || undefined,
        client: filter.client || undefined,
        productId: filter.product || undefined,
        stage: filter.stage === undefined ? "open" : filter.stage === "closed" ? "closed" : undefined,
        status: filter.stage === undefined || filter.stage === "closed" || filter.stage === "all" ? undefined : filter.stage,
        sort: filter.sort,
        desc: filter.asc ? false : undefined,
    };
}

/** SRC-4: the register with the current filters and order, as xlsx. */
export const exportApplications = (filter: ApplicationsFilter) => download(getApplicationExportXlsxUrl(applicationParams(filter)));

export function useApplications(filter: ApplicationsFilter) {
    return useApplicationList({ ...applicationParams(filter), page: filter.page ?? 1, pageSize: filter.size ?? REGISTER_PAGE_SIZE }, { query: { placeholderData: keepPreviousData } });
}

/** How many visible applications each status holds under the register's other filters. */
export function useApplicationStages(filter: ApplicationsFilter) {
    return useApplicationStageCounts(
        { number: filter.number || undefined, client: filter.client || undefined, productId: filter.product || undefined },
        { query: { placeholderData: keepPreviousData } },
    );
}

/** APP-4: what stops the application from going to review, and the product's terms for the summary. */
export function useApplicationCheck(id: number, version: number | undefined) {
    return useQuery({
        queryKey: [...apiKey`/api/applications/${id}/check`, version],
        queryFn: ({ signal }) => applicationCheck(id, { signal }),
        enabled: version !== undefined,
        staleTime: Infinity,
    });
}

/** APP-6: the schedule of the form as it is on the screen, saved or not. */
export function useSchedulePreview(id: number) {
    return useMutation({
        mutationFn: (document: ApplicationDocument) => applicationSchedule(id, { document }),
    });
}

/** APP-3: every change sends the version it was made on; a stale one is a 409. */
const ifMatch = (version: number) => ({ headers: { "If-Match": `"${version}"` } });

export const readIdentifierWorkbook = (id: number, file: File) =>
    upload<XlsxImportSheet[]>(`/api/applications/${id}/identifier-import-preview`, file);

/** The status actions; the API describes their answer as untyped, so the application is read again after one. */
const actions = {
    submit: (id: number, version: number) => applicationSubmit(id, ifMatch(version)),
    approve: (id: number, version: number, comment?: string) => applicationApprove(id, { comment: comment ?? null }, ifMatch(version)),
    reject: (id: number, version: number, comment?: string) => applicationReject(id, { comment: comment ?? null }, ifMatch(version)),
    withdraw: (id: number, version: number, comment?: string) => applicationWithdraw(id, { comment: comment ?? null }, ifMatch(version)),
};

export function useApplicationMutations(id?: number) {
    const client = useQueryClient();
    const invalidate = useInvalidate();
    const store = (application: ApplicationDto) => {
        client.setQueryData(getApplicationGetQueryKey(application.id), application);
        void invalidate("/api/applications");
    };
    const action = (name: keyof typeof actions) =>
        useMutation({
            mutationFn: ({ version, comment }: { version: number; comment?: string }) => actions[name](id!, version, comment),
            onSuccess: () => invalidate("/api/applications"),
        });

    return {
        create: useApplicationCreate({ mutation: { onSuccess: store } }),
        save: useMutation({
            mutationFn: ({ version, document }: { version: number; document: ApplicationDocument }) => applicationUpdate(id!, { document }, ifMatch(version)),
            onSuccess: store,
        }),
        submit: action("submit"),
        approve: action("approve"),
        reject: action("reject"),
        withdraw: action("withdraw"),
        upload: useMutation({
            mutationFn: ({ file, internal }: { file: File; internal: boolean }) =>
                upload<ApplicationFileDto>(`/api/applications/${id}/files${internal ? "?internal=true" : ""}`, file),
        }),
    };
}
