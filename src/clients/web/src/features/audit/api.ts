import { keepPreviousData } from "@tanstack/react-query";
import { useAuditSearch } from "@/api/generated/audit/audit";
import { useContractGetAudit } from "@/api/generated/contracts/contracts";
import type { AuditAction, AuditEntryDto, AuditSection } from "@/api/generated/model";
import { PAGE_SIZE } from "@/components/common/pagination";

/** CMN-3: a page of the journal, as the admin pages read it. */
export type { AuditPage } from "@/api/generated/model";

export interface AuditSearch {
    entity?: string;
    id?: number;
    user?: string;
    correlation?: string;
    from?: string;
    to?: string;
    section?: AuditSection;
    action?: AuditAction;
    /** Design A10: «Номер договора, лицо, логин». */
    q?: string;
    page?: number;
}

/** Design A10, «Раздел»: the part of the product an entry belongs to, as the menu names it. */
export const sectionLabels: Record<AuditSection, string> = {
    SignIn: "Вход",
    Accounts: "Учётные записи",
    Roles: "Роли",
    Access: "Доступ",
    Structure: "Структура",
    Parties: "Лица",
    Applications: "Заявления",
    Contracts: "Договоры",
    Payments: "Платежи",
    Products: "Продукты",
    Reference: "НСИ",
    Informing: "Информирование",
    Other: "Прочее",
};

export const actionLabels: Record<AuditAction, string> = { Added: "Создание", Modified: "Изменение", Deleted: "Удаление", Recorded: "Событие" };

/** The field that names the event of a Recorded entry. */
export const EVENT_FIELD = "Событие";

/** What the entry did: the event's own name for an event, the action otherwise. */
export const describeAction = (e: AuditEntryDto) =>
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
    return useContractGetAudit(contractId, { query: { enabled } });
}

export function useAuditJournal(search: AuditSearch) {
    return useAuditSearch(
        {
            page: search.page ?? 1,
            pageSize: PAGE_SIZE,
            entity: search.entity || undefined,
            entityId: search.id || undefined,
            user: search.user || undefined,
            correlationId: search.correlation || undefined,
            from: search.from || undefined,
            to: search.to || undefined,
            section: search.section,
            action: search.action,
            search: search.q || undefined,
        },
        { query: { placeholderData: keepPreviousData } },
    );
}

/** The filters of the journal as the export reads them: the same rows as on screen, without the page. */
export const exportParams = (search: AuditSearch) => ({
    entity: search.entity || undefined,
    entityId: search.id || undefined,
    user: search.user || undefined,
    correlationId: search.correlation || undefined,
    from: search.from || undefined,
    to: search.to || undefined,
    section: search.section,
    action: search.action,
    search: search.q || undefined,
});
