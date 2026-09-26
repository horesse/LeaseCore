import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, get, post, put } from "@/api/client";

export type DocumentType = "Contract" | "SupplementaryAgreement" | "Schedule";

export const documentTypeLabels: Record<DocumentType, string> = {
    Contract: "Договор лизинга",
    SupplementaryAgreement: "Допсоглашение",
    Schedule: "График платежей",
};

export interface DocumentTemplate {
    id: number;
    name: string;
    type: DocumentType;
    productId: number | null;
    productName: string | null;
    validFrom: string;
    validTo: string | null;
    forPartner: boolean;
    fileName: string;
    size: number;
    tags: string[];
    inForce: boolean;
    uploadedAt: string;
    uploadedByName: string | null;
}

export interface TagProblem {
    tag: string | null;
    message: string;
    suggestion: string | null;
}

export interface TemplateTag {
    code: string;
    name: string | null;
    where: string;
    known: boolean;
}

export interface TemplateCheck {
    tags: TemplateTag[];
    problems: TagProblem[];
}

export interface DocumentTag {
    code: string;
    name: string;
    kind: "String" | "Qr" | "Array";
    group: string;
    array: string | null;
    elementPrefix: string | null;
    sensitive: boolean;
}

export interface PrintTemplate {
    id: number;
    name: string;
    validFrom: string;
    validTo: string | null;
    allProducts: boolean;
    forPartner: boolean;
}

export interface PrintableDocument {
    type: DocumentType;
    name: string;
    revisionId: number | null;
    revisionNumber: number | null;
    template: PrintTemplate | null;
    reason: string | null;
}

export interface PrintedDocument {
    id: number;
    type: DocumentType;
    name: string;
    revisionNumber: number;
    templateName: string;
    fileName: string;
    size: number;
    masked: boolean;
    printedAt: string;
    printedByName: string | null;
}

export interface ContractDocuments {
    available: PrintableDocument[];
    printed: PrintedDocument[];
}

export function useDocumentTemplates(filter: { type?: DocumentType; product?: number }) {
    const params = new URLSearchParams();
    if (filter.type) params.set("type", filter.type);
    if (filter.product) params.set("productId", String(filter.product));
    return useQuery({
        queryKey: ["document-templates", params.toString()],
        queryFn: () => get<DocumentTemplate[]>(`/api/document-templates?${params}`),
        placeholderData: keepPreviousData,
    });
}

export function useDocumentTags(type: DocumentType) {
    return useQuery({ queryKey: ["document-tags", type], queryFn: () => get<DocumentTag[]>(`/api/document-tags?documentType=${type}`), staleTime: 60_000 });
}

function form(file: File) {
    const data = new FormData();
    data.append("file", file, file.name);
    return data;
}

/** DOC-3: what the file's tags say before it is saved; nothing is stored. */
export function checkTemplate(type: DocumentType, file: File) {
    return api<TemplateCheck>(`/api/document-templates/check?documentType=${type}`, { method: "POST", body: form(file) });
}

export interface NewTemplate {
    name: string;
    type: DocumentType;
    productId: number | null;
    validFrom: string;
    forPartner: boolean;
    file: File;
}

export function useUploadTemplate() {
    const client = useQueryClient();
    return useMutation({
        mutationFn: (t: NewTemplate) => {
            const params = new URLSearchParams({ name: t.name, documentType: t.type, validFrom: t.validFrom, forPartner: String(t.forPartner) });
            if (t.productId) params.set("productId", String(t.productId));
            return api<DocumentTemplate>(`/api/document-templates?${params}`, { method: "POST", body: form(t.file) });
        },
        onSuccess: () => void client.invalidateQueries({ queryKey: ["document-templates"] }),
    });
}

export function useUpdateTemplate() {
    const client = useQueryClient();
    return useMutation({
        mutationFn: ({ id, name, forPartner }: { id: number; name: string; forPartner: boolean }) =>
            put<DocumentTemplate>(`/api/document-templates/${id}`, { name, forPartner }),
        onSuccess: () => void client.invalidateQueries({ queryKey: ["document-templates"] }),
    });
}

export function useContractDocuments(contractId: number) {
    return useQuery({ queryKey: ["contracts", contractId, "documents"], queryFn: () => get<ContractDocuments>(`/api/contracts/${contractId}/documents`) });
}

export function usePrintDocument(contractId: number) {
    const client = useQueryClient();
    return useMutation({
        mutationFn: (type: DocumentType) => post<PrintedDocument>(`/api/contracts/${contractId}/documents`, { type }),
        onSuccess: () => void client.invalidateQueries({ queryKey: ["contracts", contractId, "documents"] }),
    });
}

export function formatSize(bytes: number): string {
    return bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} КБ` : `${(bytes / 1024 / 1024).toFixed(1).replace(".", ",")} МБ`;
}
