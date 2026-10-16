import { keepPreviousData } from "@tanstack/react-query";
import { download } from "@/api/client";
import { useApplicationList } from "@/api/generated/origination/origination";
import { getPartyExportXlsxUrl, usePartyCreate, usePartyGet, usePartyList, usePartyUpdate } from "@/api/generated/parties/parties";
import type {
    Address,
    BankAccount,
    ComplianceStatus,
    Contact,
    PartyKind,
    PartnerKind,
    PartyListParams,
    PartyRole,
    PartyRoleKind,
    SavePartyRequest,
} from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { PAGE_SIZE } from "@/components/common/pagination";

export const kindLabels: Record<PartyKind, string> = { Individual: "Физлицо", Entrepreneur: "ИП", Organization: "Юрлицо" };
export const contactKindLabels: Record<Contact["kind"], string> = { Phone: "Телефон", Email: "Эл. почта", Website: "Сайт" };
export const addressKindLabels: Record<Address["kind"], string> = { Legal: "Юридический", Actual: "Фактический", Residence: "Регистрации" };

export function roleLabel(role: PartyRole): string {
    if (role.kind === "Client") return "Клиент";
    if (role.kind === "Employee") return "Работник";
    return role.partnerKind === "Supplier" ? "Поставщик" : role.partnerKind === "Agent" ? "Агент" : "Партнёр";
}

/** Two letters for the avatar: «ООО «Альфа Агро»» → АА, «Ковалёв Андрей» → КА. */
export function initials(name: string): string {
    const words = name
        .replace(/^(ООО|ОАО|ЗАО|ЧУП|УП|ОДО|ЧТУП|АО|ИП)\s+/u, "")
        .replace(/[«»"']/g, "")
        .split(/\s+/)
        .filter((w) => /\p{L}/u.test(w));
    return words
        .slice(0, 2)
        .map((w) => w.match(/\p{L}/u)![0].toUpperCase())
        .join("");
}

export type PartySort = "name" | "unp" | "kind";

export const partnerKindLabels: Record<PartnerKind, string> = { Supplier: "Поставщик", Agent: "Агент" };

export interface PartiesFilter {
    /** Name or UNP. */
    q?: string;
    /** ORG-13: «company» shows every client of the company as cards instead of the caller's own register. */
    scope?: "company";
    /** Set by the page: «Клиенты» and «Партнёры» are the register with a role. */
    role?: PartyRoleKind;
    partnerKind?: PartnerKind;
    /** The kind tab; several kinds, comma-separated, come from older links. */
    kind?: string;
    compliance?: ComplianceStatus;
    unit?: number;
    /** Design P1: the city of the legal address. */
    city?: string;
    overdue?: boolean;
    /** The clients an employee manages. */
    managerId?: number;
    /** SRC-1: by name when not given. */
    sort?: PartySort;
    desc?: boolean;
    page?: number;
}

const partyKinds: PartyKind[] = ["Individual", "Entrepreneur", "Organization"];

/** The register's filters as query parameters, without the page; empty ones stay out of the URL. */
function partyParams(filter: PartiesFilter) {
    const kinds = filter.kind?.split(",") ?? [];
    const kind = partyKinds.filter((k) => kinds.includes(k));
    return {
        search: filter.q || undefined,
        role: filter.role,
        partnerKind: filter.partnerKind,
        kind: kind.length > 0 ? kind : undefined,
        compliance: filter.compliance,
        unitId: filter.unit || undefined,
        city: filter.city || undefined,
        overdue: filter.overdue || undefined,
        managerId: filter.managerId,
        sort: filter.sort,
        desc: filter.desc || undefined,
    } satisfies PartyListParams;
}

/** SRC-4: the register with the current filters and order, as xlsx. */
export const exportParties = (filter: PartiesFilter) => download(getPartyExportXlsxUrl(partyParams(filter)));

export function useParties(filter: PartiesFilter) {
    return usePartyList({ ...partyParams(filter), page: filter.page ?? 1, pageSize: PAGE_SIZE }, { query: { placeholderData: keepPreviousData } });
}

export function useParty(id: number | undefined, asOf?: string) {
    return usePartyGet(id ?? 0, asOf ? { asOf } : undefined, { query: { enabled: id !== undefined, placeholderData: keepPreviousData } });
}

/** The client's applications, newest first. */
export function usePartyApplications(id: number, enabled: boolean) {
    return useApplicationList({ clientId: id, pageSize: 200 }, { query: { enabled } });
}

/** The form's state: the request with the party's parts and lists always present (the API takes them as optional). */
export type SaveParty = SavePartyRequest &
    Required<Pick<SavePartyRequest, "person" | "organization" | "unp">> & {
        roles: PartyRole[];
        contacts: Contact[];
        addresses: Address[];
        bankAccounts: BankAccount[];
    };

export function usePartyMutations() {
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => invalidate("/api/parties") };
    return { create: usePartyCreate({ mutation }), update: usePartyUpdate({ mutation }) };
}
