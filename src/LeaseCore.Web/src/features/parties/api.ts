import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { download, get, post, put } from "@/api/client";
import type {
    Address,
    ApplicationListItem,
    BankAccount,
    ComplianceStatus,
    Contact,
    Organization,
    Paged,
    Party,
    PartyKind,
    PartyListItem,
    PartyRole,
    PartyRoleCounts,
    PartyRoleKind,
    PartyVersion,
    Person,
} from "@/api/types";
import { PAGE_SIZE } from "@/components/common/pagination";

export const kindLabels: Record<PartyKind, string> = { Individual: "Физлицо", Entrepreneur: "ИП", Organization: "Юрлицо" };
export const contactKindLabels: Record<Contact["kind"], string> = { Phone: "Телефон", Email: "Эл. почта" };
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

export interface PartiesFilter {
    /** Name or UNP; for pickers only, the register has no text box (Ctrl+K finds a party). */
    q?: string;
    /** The register's tab. */
    role?: PartyRoleKind;
    /** Several kinds, comma-separated in the URL. */
    kind?: string;
    compliance?: ComplianceStatus;
    unit?: number;
    overdue?: boolean;
    /** SRC-1: by name when not given. */
    sort?: PartySort;
    desc?: boolean;
    page?: number;
}

function partyParams(filter: PartiesFilter) {
    const params = new URLSearchParams({ page: String(filter.page ?? 1), pageSize: String(PAGE_SIZE) });
    if (filter.q) params.set("search", filter.q);
    for (const kind of filter.kind?.split(",") ?? []) params.append("kind", kind);
    if (filter.role) params.set("role", filter.role);
    if (filter.compliance) params.set("compliance", filter.compliance);
    if (filter.unit) params.set("unitId", String(filter.unit));
    if (filter.overdue) params.set("overdue", "true");
    if (filter.sort) params.set("sort", filter.sort);
    if (filter.desc) params.set("desc", "true");
    return params;
}

/** SRC-4: the register with the current filters and order, as xlsx. */
export const exportParties = (filter: PartiesFilter) => download(`/api/parties/export?${partyParams(filter)}`);

export interface PartyPage extends Paged<PartyListItem> {
    counts: PartyRoleCounts;
}

export function useParties(filter: PartiesFilter) {
    const params = partyParams(filter);
    return useQuery({
        queryKey: ["parties", "list", params.toString()],
        queryFn: () => get<PartyPage>(`/api/parties?${params}`),
        placeholderData: keepPreviousData,
    });
}

export function useParty(id: number | undefined, asOf?: string) {
    return useQuery({
        queryKey: ["parties", id, asOf ?? "now"],
        queryFn: () => get<Party>(`/api/parties/${id}${asOf ? `?asOf=${encodeURIComponent(asOf)}` : ""}`),
        enabled: id !== undefined,
        placeholderData: keepPreviousData,
    });
}

/** PER-4: newest version first. A partner has no history (staff only), so the query is off for it. */
export function usePartyHistory(id: number | undefined, enabled = true) {
    return useQuery({
        queryKey: ["parties", id, "history"],
        queryFn: () => get<PartyVersion[]>(`/api/parties/${id}/history`),
        enabled: enabled && id !== undefined,
    });
}

/** The client's applications, newest first. */
export function usePartyApplications(id: number, enabled: boolean) {
    return useQuery({
        queryKey: ["applications", "list", "client", id],
        queryFn: () => get<Paged<ApplicationListItem>>(`/api/applications?clientId=${id}&pageSize=200`),
        enabled,
    });
}

export interface DuplicateCheck {
    exists: boolean;
    servingUnitName: string | null;
    /** Only when the viewer sees the existing party (ORG-7). */
    partyId: number | null;
    displayName: string | null;
    roles: PartyRole[] | null;
}

/** PER-5: is there a party with this UNP or document, before the rest of the card is filled in. */
export function useDuplicateCheck() {
    return useMutation({
        mutationFn: (body: { unp: string | null; documentType: string | null; documentNumber: string | null }) =>
            post<DuplicateCheck>("/api/parties/check-duplicate", body),
    });
}

export interface SaveParty {
    kind: PartyKind;
    person: Person | null;
    organization: Organization | null;
    unp: string | null;
    roles: PartyRole[];
    contacts: Contact[];
    addresses: Address[];
    bankAccounts: BankAccount[];
}

export function usePartyMutations() {
    const client = useQueryClient();
    const invalidate = () => client.invalidateQueries({ queryKey: ["parties"] });
    return {
        create: useMutation({ mutationFn: (body: SaveParty) => post<Party>("/api/parties", body), onSuccess: invalidate }),
        update: useMutation({ mutationFn: ({ id, ...body }: SaveParty & { id: number }) => put<Party>(`/api/parties/${id}`, body), onSuccess: invalidate }),
    };
}
