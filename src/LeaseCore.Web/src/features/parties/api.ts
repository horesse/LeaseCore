import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { download, get, post, put } from "@/api/client";
import type { Address, BankAccount, Contact, Organization, Paged, Party, PartyKind, PartyListItem, PartyRole, PartyVersion, Person } from "@/api/types";
import { PAGE_SIZE } from "@/components/common/pagination";

export const kindLabels: Record<PartyKind, string> = { Individual: "Физлицо", Entrepreneur: "ИП", Organization: "Юрлицо" };
export const contactKindLabels: Record<Contact["kind"], string> = { Phone: "Телефон", Email: "Эл. почта" };
export const addressKindLabels: Record<Address["kind"], string> = { Legal: "Юридический", Actual: "Фактический", Residence: "Регистрации" };

export function roleLabel(role: PartyRole): string {
    if (role.kind === "Client") return "Клиент";
    if (role.kind === "Employee") return "Работник";
    return role.partnerKind === "Supplier" ? "Партнёр: поставщик" : role.partnerKind === "Agent" ? "Партнёр: агент" : "Партнёр";
}

export type PartySort = "name" | "unp" | "kind";

export interface PartiesFilter {
    q?: string;
    kind?: string;
    role?: string;
    /** SRC-1: by name when not given. */
    sort?: PartySort;
    desc?: boolean;
    page?: number;
}

function partyParams(filter: PartiesFilter) {
    const params = new URLSearchParams({ page: String(filter.page ?? 1), pageSize: String(PAGE_SIZE) });
    if (filter.q) params.set("search", filter.q);
    if (filter.kind) params.set("kind", filter.kind);
    if (filter.role) params.set("role", filter.role);
    if (filter.sort) params.set("sort", filter.sort);
    if (filter.desc) params.set("desc", "true");
    return params;
}

/** SRC-4: the register with the current filters and order, as xlsx. */
export const exportParties = (filter: PartiesFilter) => download(`/api/parties/export?${partyParams(filter)}`);

export function useParties(filter: PartiesFilter) {
    const params = partyParams(filter);
    return useQuery({
        queryKey: ["parties", "list", params.toString()],
        queryFn: () => get<Paged<PartyListItem>>(`/api/parties?${params}`),
        placeholderData: keepPreviousData,
    });
}

export function useParty(id: number | undefined, asOf?: string) {
    return useQuery({
        queryKey: ["parties", id, asOf ?? "now"],
        queryFn: () => get<Party>(`/api/parties/${id}${asOf ? `?asOf=${encodeURIComponent(asOf)}` : ""}`),
        enabled: id !== undefined,
    });
}

export function usePartyHistory(id: number | undefined) {
    return useQuery({ queryKey: ["parties", id, "history"], queryFn: () => get<PartyVersion[]>(`/api/parties/${id}/history`), enabled: id !== undefined });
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
