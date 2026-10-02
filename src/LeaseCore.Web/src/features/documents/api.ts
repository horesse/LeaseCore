import { keepPreviousData, useMutation } from "@tanstack/react-query";
import { upload } from "@/api/client";
import { useContractDocumentGenerate } from "@/api/generated/contracts/contracts";
import { getDocumentTemplateCheckUrl, getDocumentTemplateCreateUrl, useDocumentTemplateList, useDocumentTemplateUpdate } from "@/api/generated/document-templates/document-templates";
import type { DocumentTemplateDto, DocumentType, TemplateCheckDto } from "@/api/generated/model";
import { apiKey, useInvalidate } from "@/api/query";

export type { DocumentType } from "@/api/generated/model";

export const documentTypeLabels: Record<DocumentType, string> = {
    Contract: "Договор лизинга",
    SupplementaryAgreement: "Допсоглашение",
    Schedule: "График платежей",
};

export function useDocumentTemplates(filter: { type?: DocumentType; product?: number }) {
    return useDocumentTemplateList({ type: filter.type, productId: filter.product || undefined }, { query: { placeholderData: keepPreviousData } });
}

/** DOC-3: what the file's tags say before it is saved; nothing is stored. */
export function checkTemplate(type: DocumentType, file: File) {
    return upload<TemplateCheckDto>(getDocumentTemplateCheckUrl({ documentType: type }), file);
}

export interface NewTemplate {
    name: string;
    type: DocumentType;
    productId: number | null;
    validFrom: string;
    forPartner: boolean;
    file: File;
}

/** The file goes as multipart/form-data, the rest in the query string. */
export function useUploadTemplate() {
    const invalidate = useInvalidate();
    return useMutation({
        mutationFn: (t: NewTemplate) =>
            upload<DocumentTemplateDto>(
                getDocumentTemplateCreateUrl({ name: t.name, documentType: t.type, validFrom: t.validFrom, forPartner: t.forPartner, productId: t.productId || undefined }),
                t.file,
            ),
        onSuccess: () => void invalidate("/api/document-templates"),
    });
}

export function useUpdateTemplate() {
    const invalidate = useInvalidate();
    return useDocumentTemplateUpdate({ mutation: { onSuccess: () => void invalidate("/api/document-templates") } });
}

/** DOC-3: prints a document of the contract and refreshes its «Документы» tab. */
export function usePrintDocument() {
    const invalidate = useInvalidate();
    return useContractDocumentGenerate({ mutation: { onSuccess: (_, { id }) => void invalidate(apiKey`/api/contracts/${id}/documents`) } });
}

export function formatSize(bytes: number): string {
    return bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} КБ` : `${(bytes / 1024 / 1024).toFixed(1).replace(".", ",")} МБ`;
}
