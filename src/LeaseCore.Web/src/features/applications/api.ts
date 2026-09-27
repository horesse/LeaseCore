import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, download, get, post, upload } from "@/api/client";
import type { Application, ApplicationCheck, ApplicationDocument, ApplicationFile, ApplicationListItem, ApplicationStatus, FileKind, Paged, ParticipantRole, SchedulePreview } from "@/api/types";
import { PAGE_SIZE } from "@/components/common/pagination";

export const statusLabels: Record<ApplicationStatus, string> = {
    Draft: "Черновик",
    UnderReview: "На рассмотрении",
    Approved: "Одобрено",
    Rejected: "Отклонено",
    Contracted: "Договор заключён",
    Withdrawn: "Отозвано клиентом",
};

export const participantRoleLabels: Record<ParticipantRole, string> = { Guarantor: "Поручитель", CoLessee: "Солизингополучатель", Agent: "Агент" };

export const fileKindLabels: Record<FileKind, string> = { Pdf: "PDF", Jpeg: "JPG", Png: "PNG", Docx: "DOCX", Xlsx: "XLSX" };

/** Section 5 limits, repeated for the hint; the server enforces them. */
export const fileLimits = { maxFileMb: 20, maxFiles: 20, maxTotalMb: 100, accept: ".pdf,.jpg,.jpeg,.png,.docx,.xlsx" };

export type ApplicationSort = "number" | "date" | "client" | "product" | "cost" | "status";

/**
 * The register's stage cards (вне ТЗ). No stage means the applications without a contract yet
 * (draft, under review, approved); "closed" is rejected and withdrawn together.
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
}

function applicationParams(filter: ApplicationsFilter) {
    const params = new URLSearchParams({ page: String(filter.page ?? 1), pageSize: String(PAGE_SIZE) });
    if (filter.number) params.set("number", filter.number);
    if (filter.client) params.set("client", filter.client);
    if (filter.product) params.set("productId", String(filter.product));
    if (filter.stage === undefined) params.set("stage", "open");
    else if (filter.stage === "closed") params.set("stage", "closed");
    else if (filter.stage !== "all") params.set("status", filter.stage);
    if (filter.sort) params.set("sort", filter.sort);
    if (filter.asc) params.set("desc", "false");
    return params;
}

/** SRC-4: the register with the current filters and order, as xlsx. */
export const exportApplications = (filter: ApplicationsFilter) => download(`/api/applications/export?${applicationParams(filter)}`);

export function useApplications(filter: ApplicationsFilter) {
    const params = applicationParams(filter);
    return useQuery({
        queryKey: ["applications", "list", params.toString()],
        queryFn: () => get<Paged<ApplicationListItem>>(`/api/applications?${params}`),
        placeholderData: keepPreviousData,
    });
}

/** How many visible applications each status holds under the register's other filters. */
export function useApplicationStages(filter: ApplicationsFilter) {
    const params = new URLSearchParams();
    if (filter.number) params.set("number", filter.number);
    if (filter.client) params.set("client", filter.client);
    if (filter.product) params.set("productId", String(filter.product));
    return useQuery({
        queryKey: ["applications", "stages", params.toString()],
        queryFn: () => get<{ status: ApplicationStatus; count: number }[]>(`/api/applications/stages?${params}`),
        placeholderData: keepPreviousData,
    });
}

export function useApplication(id: number) {
    return useQuery({ queryKey: ["applications", id], queryFn: () => get<Application>(`/api/applications/${id}`) });
}

/** APP-4: what stops the application from going to review, and the product's terms for the summary. */
export function useApplicationCheck(id: number, version: number | undefined) {
    return useQuery({
        queryKey: ["applications", id, "check", version],
        queryFn: () => post<ApplicationCheck>(`/api/applications/${id}/check`),
        enabled: version !== undefined,
        staleTime: Infinity,
    });
}

/** APP-6: the schedule of the form as it is on the screen, saved or not. */
export function useSchedulePreview(id: number) {
    return useMutation({
        mutationFn: (document: ApplicationDocument) => post<SchedulePreview>(`/api/applications/${id}/schedule`, { document }),
    });
}

/** APP-3: every change sends the version it was made on; a stale one is a 409. */
const ifMatch = (version: number) => ({ "If-Match": `"${version}"` });

export function useApplicationMutations(id?: number) {
    const client = useQueryClient();
    const store = (application: Application) => {
        client.setQueryData(["applications", application.id], application);
        void client.invalidateQueries({ queryKey: ["applications", "list"] });
    };
    const action = (name: string) =>
        useMutation({
            mutationFn: ({ version, comment }: { version: number; comment?: string }) =>
                api<Application>(`/api/applications/${id}/${name}`, { method: "POST", body: { comment: comment ?? null }, headers: ifMatch(version) }),
            onSuccess: store,
        });

    return {
        create: useMutation({
            mutationFn: (body: { productId: number; document: ApplicationDocument }) => post<Application>("/api/applications", body),
            onSuccess: store,
        }),
        save: useMutation({
            mutationFn: ({ version, document }: { version: number; document: ApplicationDocument }) =>
                api<Application>(`/api/applications/${id}`, { method: "PUT", body: { document }, headers: ifMatch(version) }),
            onSuccess: store,
        }),
        submit: action("submit"),
        approve: action("approve"),
        reject: action("reject"),
        withdraw: action("withdraw"),
        upload: useMutation({
            mutationFn: ({ file, internal }: { file: File; internal: boolean }) =>
                upload<ApplicationFile>(`/api/applications/${id}/files${internal ? "?internal=true" : ""}`, file),
        }),
    };
}
