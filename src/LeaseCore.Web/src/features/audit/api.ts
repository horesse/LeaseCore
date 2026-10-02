import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { get } from "@/api/client";
import { PAGE_SIZE } from "@/components/common/pagination";

/** Recorded: an event of an event-sourced aggregate (applications, contracts); its name is the first change, «Событие». */
export type AuditAction = "Added" | "Modified" | "Deleted" | "Recorded";

/** CMN-3: one field of an audit entry; masked by the API for a caller without pii.read (ORG-9). */
export interface AuditChange {
    field: string;
    old: string | null;
    new: string | null;
    mask: "Partial" | "Full" | null;
    /** A JSON document or a file: the journal says the field changed, not how. */
    opaque: boolean;
}

export interface AuditEntry {
    id: number;
    occurredAt: string;
    userId: string;
    userName: string | null;
    correlationId: string | null;
    entity: string;
    entityId: number | null;
    action: AuditAction;
    rootEntity: string | null;
    rootId: number | null;
    changes: AuditChange[];
}

export interface AuditPage {
    items: AuditEntry[];
    total: number;
    page: number;
    pageSize: number;
}

export interface AuditSearch {
    entity?: string;
    id?: number;
    user?: string;
    correlation?: string;
    from?: string;
    to?: string;
    page?: number;
}

export const actionLabels: Record<AuditAction, string> = { Added: "Создание", Modified: "Изменение", Deleted: "Удаление", Recorded: "Событие" };

/** The field that names the event of a Recorded entry. */
export const EVENT_FIELD = "Событие";

/** What the entry did: the event's own name for an event, the action otherwise. */
export const describeAction = (e: AuditEntry) =>
    e.action === "Recorded" ? (e.changes.find((c) => c.field === EVENT_FIELD)?.new ?? actionLabels.Recorded) : actionLabels[e.action];

/** Module schema and entity as the journal names them, in the words of the menu. */
export const entityLabels: Record<string, string> = {
    "parties.Party": "Лицо",
    "parties.ComplianceDecision": "Решение комплаенса",
    "parties.Employee": "Сотрудник",
    "parties.EmployeeAssignment": "Назначение сотрудника",
    "parties.OrgUnit": "Подразделение",
    "reference.ReferenceDictionary": "Справочник",
    "reference.DictionaryEntry": "Значение справочника",
    "reference.ExchangeRate": "Курс валюты",
    "catalog.CharacteristicDefinition": "Характеристика",
    "catalog.AssetType": "Вид имущества",
    "catalog.AssetSchemaVersion": "Версия схемы вида",
    "products.Product": "Продукт",
    "products.ProductVersion": "Версия продукта",
    "products.DocumentTemplate": "Шаблон документа",
    "origination.Application": "Заявление",
    "origination.ApplicationFile": "Файл заявления",
    "contracts.Contract": "Договор",
    "contracts.Revision": "Редакция договора",
    "contracts.RevisionDraft": "Черновик допсоглашения",
    "contracts.PrintedDocument": "Печатный документ",
    "billing.Account": "Лицевой счёт",
    "billing.Payment": "Платёж",
};

export const entityLabel = (entity: string) => entityLabels[entity] ?? entity;

/** CMN-3: the contract's «История» tab. */
export function useContractAudit(contractId: number, enabled = true) {
    return useQuery({
        queryKey: ["audit", "contract", contractId],
        queryFn: () => get<AuditEntry[]>(`/api/contracts/${contractId}/audit`),
        enabled,
    });
}

export function useAuditJournal(search: AuditSearch) {
    const params = new URLSearchParams({ page: String(search.page ?? 1), pageSize: String(PAGE_SIZE) });
    if (search.entity) params.set("entity", search.entity);
    if (search.id) params.set("entityId", String(search.id));
    if (search.user) params.set("user", search.user);
    if (search.correlation) params.set("correlationId", search.correlation);
    if (search.from) params.set("from", search.from);
    if (search.to) params.set("to", search.to);
    return useQuery({
        queryKey: ["audit", "journal", params.toString()],
        queryFn: () => get<AuditPage>(`/api/audit?${params}`),
        placeholderData: keepPreviousData,
    });
}
