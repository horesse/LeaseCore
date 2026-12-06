import { EditDrawer } from "@/components/common/modal";
import * as React from "react";
import { Link } from "@tanstack/react-router";
import { useToast } from "@/components/ui/notification";
import { useAccountAdminAccountlessEmployees, useAccountAdminPartnerCandidates } from "@/api/generated/access/access";
import type { AccountKind, PartnerCandidateDto } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { SearchInput } from "@/components/common/search-input";
import { useDebounced } from "@/lib/use-debounced";
import { partnerKindLabels } from "@/features/parties/api";
import { useAccessMutations } from "./api";
import { Badge, ChoiceCard, Note } from "@/components/common/detail-ui";

/** Who of a partner signs in: one of its employees, or the partner itself (an entrepreneur, an individual). */
export interface PartnerChoice {
    partner: PartnerCandidateDto | null;
    /** The partner's employee; null for the partner itself. */
    orgEmployeeId: number | null;
}

export const emptyPartnerChoice: PartnerChoice = { partner: null, orgEmployeeId: null };

const shortOf = (name: string) => {
    const [last, first, middle] = name.split(/\s+/);
    return first ? `${last} ${first[0]}.${middle ? ` ${middle[0]}.` : ""}` : name;
};

/** What the partner will see once the account is linked, as the note of A3 says it. */
export function partnerNote(choice: PartnerChoice) {
    if (!choice.partner) return "Партнёр увидит заявления и договоры, в которых участвует.";
    const who = choice.orgEmployeeId ? shortOf(choice.partner.people.find((p) => p.orgEmployeeId === choice.orgEmployeeId)?.name ?? "") : choice.partner.name;
    return `После связи ${who} увидит заявления и договоры ${choice.partner.name}. Учётную запись сотрудника компании можно связать только с физлицом с ролью «Работник».`;
}

export const partnerReady = (choice: PartnerChoice) =>
    !!choice.partner && (choice.orgEmployeeId !== null || choice.partner.partyKind !== "Organization");

/**
 * Design A3, A4: the partner on the left (found by name or UNP, the one of the e-mail's domain first) and who of it signs
 * in on the right: one of its employees, or the partner itself when it is an entrepreneur or an individual.
 */
export function PartnerPicker({ email, value, onChange }: { email: string | null; value: PartnerChoice; onChange: (value: PartnerChoice) => void }) {
    const [text, setText] = React.useState("");
    const search = useDebounced(text.trim());
    const candidates = useAccountAdminPartnerCandidates({ search: search || undefined, email: email ?? undefined });
    const list = candidates.data ?? [];

    // The partner of the e-mail's domain is the likely one: chosen until the administrator picks another.
    React.useEffect(() => {
        if (!value.partner && list[0]?.domainMatches) pick(list[0]);
    }, [list]);

    function pick(partner: PartnerCandidateDto) {
        const domain = email?.split("@")[1]?.toLowerCase();
        const match = partner.people.find((p) => domain && p.workEmail?.toLowerCase().endsWith(`@${domain}`)) ?? partner.people[0];
        onChange({ partner, orgEmployeeId: match?.orgEmployeeId ?? null });
    }

    const partner = value.partner;
    return (
        <div className="grid grid-cols-2 gap-5">
            <div className="flex min-w-0 flex-col gap-2">
                <span className="text-[13px] text-muted-foreground">Организация или ИП — партнёр</span>
                <SearchInput aria-label="Поиск партнёра" placeholder="Название или УНП" value={text} onChange={(e) => setText(e.target.value)} />
                <div className="flex max-h-72 flex-col gap-2 overflow-y-auto" role="radiogroup" aria-label="Партнёр">
                    {candidates.isLoading ? (
                        <Skeleton className="h-20" />
                    ) : list.length === 0 ? (
                        <p className="py-2 text-[13px] text-muted-foreground">Партнёров не нашлось.</p>
                    ) : (
                        list.map((c) => (
                            <ChoiceCard key={c.partyId} name="link-partner" checked={partner?.partyId === c.partyId} onSelect={() => pick(c)}>
                                <span className="font-semibold">{c.name}</span>
                                <span className="flex flex-wrap items-center gap-1.5 text-zinc-600">
                                    {c.unp ? `УНП ${c.unp}` : "без УНП"}
                                    {c.partnerKind && <Badge>{partnerKindLabels[c.partnerKind]}</Badge>}
                                </span>
                                {c.domainMatches && <span className="text-xs text-green-700">Совпадает домен e-mail</span>}
                            </ChoiceCard>
                        ))
                    )}
                </div>
            </div>
            <div className="flex min-w-0 flex-col gap-2">
                <span className="text-[13px] text-muted-foreground">Кто входит под этой записью</span>
                {!partner ? (
                    <p className="py-2 text-[13px] text-muted-foreground">Сначала выберите партнёра.</p>
                ) : (
                    <div className="flex flex-col gap-2" role="radiogroup" aria-label="Кто входит">
                        {partner.people.map((p) => (
                            <ChoiceCard
                                key={p.orgEmployeeId}
                                name="link-person"
                                checked={value.orgEmployeeId === p.orgEmployeeId}
                                onSelect={() => onChange({ partner, orgEmployeeId: p.orgEmployeeId })}
                            >
                                <span className="font-semibold">{p.name}</span>
                                <span className="text-zinc-600">
                                    сотрудник {partner.name}
                                    {p.position ? `, ${p.position.toLowerCase()}` : ""}
                                </span>
                            </ChoiceCard>
                        ))}
                        <Link
                            to="/parties/$partyId"
                            params={{ partyId: String(partner.partyId) }}
                            search={{ tab: "employees" } as never}
                            className="flex flex-col gap-0.5 border bg-card px-3.5 py-3 pl-[38px] text-[13px] leading-[1.4] hover:bg-zinc-50"
                        >
                            <span className="font-semibold">Другой сотрудник партнёра</span>
                            <span className="text-zinc-600">выбрать или добавить в карточку партнёра</span>
                        </Link>
                        {partner.partyKind !== "Organization" && (
                            <ChoiceCard name="link-person" checked={value.orgEmployeeId === null} onSelect={() => onChange({ partner, orgEmployeeId: null })}>
                                <span className="font-semibold">Сам партнёр</span>
                                <span className="text-zinc-600">для ИП и физлица-партнёра</span>
                            </ChoiceCard>
                        )}
                    </div>
                )}
            </div>
        </div>
    );
}

/** An employee without an account, to link a staff account with (design A3 for an employee's account, A4). */
export function EmployeePicker({ value, onChange }: { value: number | null; onChange: (id: number, email: string | null) => void }) {
    const [text, setText] = React.useState("");
    const employees = useAccountAdminAccountlessEmployees();
    const q = text.trim().toLowerCase();
    const list = (employees.data ?? []).filter((e) => !q || e.fullName.toLowerCase().includes(q) || e.personnelNumber.includes(q));
    return (
        <div className="flex flex-col gap-2">
            <span className="text-[13px] text-muted-foreground">Сотрудник без учётной записи</span>
            {(employees.data?.length ?? 0) > 4 && (
                <SearchInput aria-label="Поиск сотрудника" placeholder="ФИО или табельный номер" value={text} onChange={(e) => setText(e.target.value)} />
            )}
            <div className="flex max-h-60 flex-col gap-2 overflow-y-auto" role="radiogroup" aria-label="Сотрудник">
                {employees.isLoading ? (
                    <Skeleton className="h-16" />
                ) : list.length === 0 ? (
                    <p className="py-2 text-[13px] text-muted-foreground">У всех работающих сотрудников уже есть учётные записи.</p>
                ) : (
                    list.map((e) => (
                        <ChoiceCard key={e.employeeId} name="account-employee" checked={value === e.employeeId} onSelect={() => onChange(e.employeeId, e.workEmail)}>
                            <span>
                                <b className="font-semibold">{e.fullName}</b> <span className="font-mono text-xs text-muted-foreground">{e.personnelNumber}</span>
                            </span>
                            <span className="text-zinc-600">{e.details}</span>
                        </ChoiceCard>
                    ))
                )}
            </div>
        </div>
    );
}

/** Design A3 «Связать с лицом»: a partner's account with a partner and who signs in, a staff account with an employee. */
export function LinkDialog({
    account,
    onClose,
}: {
    account: { subject: string; login: string; email: string | null; kind: AccountKind } | null;
    onClose: () => void;
}) {
    const toast = useToast();
    const { link } = useAccessMutations();
    const [partner, setPartner] = React.useState<PartnerChoice>(emptyPartnerChoice);
    const [employeeId, setEmployeeId] = React.useState<number | null>(null);

    React.useEffect(() => {
        setPartner(emptyPartnerChoice);
        setEmployeeId(null);
        link.reset();
    }, [account?.subject]);

    const isPartner = account?.kind === "Partner";
    const ready = isPartner ? partnerReady(partner) : employeeId !== null;
    const submit = () => {
        if (!account || !ready) return;
        link.mutate(
            {
                subject: account.subject,
                data: isPartner
                    ? { kind: "Partner", employeeId: null, partnerId: partner.partner!.partyId, orgEmployeeId: partner.orgEmployeeId }
                    : { kind: "Employee", employeeId, partnerId: null, orgEmployeeId: null },
            },
            { onSuccess: () => (toast.success(`Учётная запись ${account.login} связана`), onClose()) },
        );
    };

    return (
        <EditDrawer
            open={account !== null}
            onClose={onClose}
            size="card"
            title="Связать с лицом"
            description={
                account && (
                    <>
                        <span className="font-mono">{account.login}</span>
                        {account.email && account.email !== account.login ? ` · ${account.email}` : ""} ·{" "}
                        {isPartner ? "партнёрская учётная запись" : "учётная запись сотрудника"}
                    </>
                )
            }
            onSubmit={submit}
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={link.isPending} disabled={!ready}>
                        Связать
                    </Button>
                </>
            }
        >
            <ErrorBanner error={link.error} />
            {account &&
                (isPartner ? (
                    <PartnerPicker email={account.email} value={partner} onChange={setPartner} />
                ) : (
                    <EmployeePicker value={employeeId} onChange={(id) => setEmployeeId(id)} />
                ))}
            <Note>
                {isPartner
                    ? partnerNote(partner)
                    : "Учётная запись сотрудника связывается только с физлицом, у которого есть роль «Работник». Сразу будет «Базовый доступ» к его подразделению."}
            </Note>
        </EditDrawer>
    );
}
