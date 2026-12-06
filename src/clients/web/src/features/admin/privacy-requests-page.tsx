import { useState, type FormEvent, type ReactNode } from "react";
import { Card } from "antd";
import { Link } from "@tanstack/react-router";
import {
    privacyConsentRecord, privacyConsentWithdraw, privacyRequestComplete, privacyRequestEraseProfileCopies, privacyRequestRegister,
    usePrivacyConsentList, usePrivacyRequestList,
} from "@/api/generated/access/access";
import type { PrivacyDataLocation, PrivacyRequest, PrivacyRequestKind, PrivacyRequestOutcome } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { PageHeader } from "@/components/common/page-header";
import { PartyPicker } from "@/components/common/party-picker";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { formatDate, formatMoment, today } from "@/lib/format";
import { AdminLayout } from "./admin-layout";

const kinds: Record<PrivacyRequestKind, string> = {
    Information: "Сведения об обработке", Correction: "Исправление", ThirdPartyDisclosure: "Сведения о предоставлении",
    Erasure: "Прекращение обработки и удаление", Withdrawal: "Отзыв согласия",
};

const outcomes: Record<PrivacyRequestOutcome, string> = {
    Provided: "Сведения предоставлены", Corrected: "Данные исправлены", Erased: "Данные удалены",
    Restricted: "Обработка заблокирована", Refused: "Мотивированный отказ", Withdrawn: "Согласие отозвано",
};

const eligibleOutcomes: Record<PrivacyRequestKind, PrivacyRequestOutcome[]> = {
    Information: ["Provided", "Refused"], Correction: ["Corrected", "Refused"], ThirdPartyDisclosure: ["Provided", "Refused"],
    Erasure: ["Erased", "Restricted", "Refused"], Withdrawal: ["Withdrawn", "Erased", "Restricted", "Refused"],
};

const locations: Record<PrivacyDataLocation, string> = {
    Parties: "Карточка, история и вложения", Origination: "Заявления и сделки",
    ContractsAndBilling: "Договоры, печатные документы и расчёты", SearchAndExports: "Поиск и выгрузки",
    AuditAndMessages: "Аудит, уведомления и очереди", Accounts: "Учётные записи и каталог",
    BackupsAndProcessors: "Резервные копии и уполномоченные лица",
};

export function PrivacyRequestsPage() {
    const [partyId, setPartyId] = useState<number | null>(null);
    return (
        <AdminLayout active="data-rights">
            <PageHeader crumbs={[{ label: "Администрирование", to: "/admin" }, { label: "Обращения и согласия" }]} title="Обращения и согласия" />
            <div className="grid max-w-5xl gap-4">
                <Field label="Субъект персональных данных" htmlFor="rights-party">
                    <PartyPicker id="rights-party" label="Субъект персональных данных" kinds={["Individual", "Entrepreneur"]} value={partyId} onChange={setPartyId} />
                </Field>
                {partyId !== null && <SubjectRecords key={partyId} partyId={partyId} />}
            </div>
        </AdminLayout>
    );
}

function SubjectRecords({ partyId }: { partyId: number }) {
    const requests = usePrivacyRequestList(partyId);
    const consents = usePrivacyConsentList(partyId);
    const [kind, setKind] = useState<PrivacyRequestKind>("Information");
    const [closing, setClosing] = useState<PrivacyRequest>();
    const [withdrawing, setWithdrawing] = useState<number>();

    return (
        <>
            <Link to="/parties/$partyId" params={{ partyId: String(partyId) }} className="text-primary">Открыть карточку лица</Link>
            <ErrorBanner error={requests.error || consents.error} />
            <Card title="Обращения">
                <div className="grid gap-3">
                    {requests.data?.map(request => (
                        <div key={request.id} className="flex flex-wrap items-center justify-between gap-2 border-b pb-2">
                            <span>{request.intakeReference} · {kinds[request.kind]} · срок {formatDate(request.dueOn)}{request.outcome ? ` · ${outcomes[request.outcome]}` : ""}</span>
                            {!request.closedAt && <Button variant="outline" onClick={() => setClosing(request)}>Зарегистрировать ответ</Button>}
                        </div>
                    ))}
                    {closing && <RequestCompletion key={closing.id} partyId={partyId} request={closing} onSaved={() => {
                        setClosing(undefined);
                        void requests.refetch();
                    }} onCopiesErased={updated => {
                        setClosing(updated);
                        void requests.refetch();
                    }} />}
                    {requests.isSuccess && !closing && (
                        <ReferenceForm action="Зарегистрировать обращение" onSave={async data => {
                            await privacyRequestRegister(partyId, {
                                kind, intakeReference: value(data, "intake"), verificationReference: value(data, "verification"),
                                receivedOn: value(data, "received"),
                            });
                            await requests.refetch();
                        }}>
                            <Field label="Вид обращения" htmlFor="rights-kind">
                                <SelectField id="rights-kind" value={kind} onChange={choice => setKind(choice as PrivacyRequestKind)}>
                                    {Object.entries(kinds).map(([code, label]) => <option key={code} value={code}>{label}</option>)}
                                </SelectField>
                            </Field>
                            <ReferenceField name="intake" label="Номер заявления" />
                            <ReferenceField name="verification" label="Реквизиты подтверждения личности" />
                            <ReferenceField name="received" label="Дата получения" type="date" defaultValue={today()} />
                        </ReferenceForm>
                    )}
                </div>
            </Card>
            <Card title="Согласия">
                <div className="grid gap-3">
                    {consents.data?.map(consent => (
                        <div key={consent.id} className="flex flex-wrap items-center justify-between gap-2 border-b pb-2">
                            <span>{consent.purpose} · {consent.evidenceReference} · {consent.withdrawnAt ? `отозвано ${formatMoment(consent.withdrawnAt)}` : `до ${formatDate(consent.expiresOn)}`}</span>
                            {!consent.withdrawnAt && <Button variant="outline" onClick={() => setWithdrawing(consent.id)}>Зарегистрировать отзыв</Button>}
                        </div>
                    ))}
                    {withdrawing !== undefined ? (
                        <ReferenceForm key={withdrawing} action="Сохранить отзыв" onCancel={() => setWithdrawing(undefined)} onSave={async data => {
                            await privacyConsentWithdraw(partyId, withdrawing, { evidenceReference: value(data, "withdrawal") });
                            setWithdrawing(undefined);
                            await consents.refetch();
                        }}>
                            <ReferenceField name="withdrawal" label="Номер подтверждённого отзыва" />
                        </ReferenceForm>
                    ) : consents.isSuccess && (
                        <ReferenceForm action="Зарегистрировать согласие" onSave={async data => {
                            await privacyConsentRecord(partyId, {
                                purpose: value(data, "purpose"), noticeVersion: value(data, "notice"),
                                evidenceReference: value(data, "consent"), grantedOn: value(data, "granted"), expiresOn: value(data, "expires"),
                            });
                            await consents.refetch();
                        }}>
                            <ReferenceField name="purpose" label="Цель обработки" maxLength={200} />
                            <ReferenceField name="notice" label="Версия уведомления" maxLength={64} />
                            <ReferenceField name="consent" label="Реквизиты подтверждения согласия" />
                            <ReferenceField name="granted" label="Дата согласия" type="date" defaultValue={today()} />
                            <ReferenceField name="expires" label="Окончание срока" type="date" />
                        </ReferenceForm>
                    )}
                </div>
            </Card>
        </>
    );
}

function RequestCompletion({ partyId, request, onSaved, onCopiesErased }: {
    partyId: number; request: PrivacyRequest; onSaved: () => void; onCopiesErased: (updated: PrivacyRequest) => void;
}) {
    const [outcome, setOutcome] = useState<PrivacyRequestOutcome>(eligibleOutcomes[request.kind][0]);
    const [eraseCopies, setEraseCopies] = useState(false);
    if (eraseCopies && request.copiesErasedAt == null) {
        return (
            <ReferenceForm action="Удалить копии карточки" onCancel={() => setEraseCopies(false)} onSave={async data => {
                onCopiesErased(await privacyRequestEraseProfileCopies(partyId, request.id, { approvalReference: value(data, "copies-approval") }));
                setEraseCopies(false);
            }}>
                <p className="sm:col-span-2">Удаляются завершённые версии карточки и её строки в журнале изменений. Текущая версия остаётся в карточке.</p>
                <ReferenceField name="copies-approval" label="Реквизиты утверждённого решения об удалении копий" />
            </ReferenceForm>
        );
    }

    return (
        <>
        {request.copiesErasedAt ? <p>Копии карточки удалены {formatMoment(request.copiesErasedAt)}.</p>
            : (request.kind === "Erasure" || request.kind === "Withdrawal") && (
                <div><Button variant="outline" type="button" onClick={() => setEraseCopies(true)}>Удалить историю и журнал карточки</Button></div>
            )}
        <ReferenceForm action="Закрыть обращение" onSave={async data => {
            await privacyRequestComplete(partyId, request.id, {
                outcome, decisionReference: value(data, "decision"), replyReference: value(data, "reply"),
                locations: (Object.keys(locations) as PrivacyDataLocation[]).map(location => ({ location, evidenceReference: value(data, location) })),
            });
            onSaved();
        }}>
            <Field label="Результат по обращению" htmlFor="rights-outcome">
                <SelectField id="rights-outcome" value={outcome} onChange={choice => setOutcome(choice as PrivacyRequestOutcome)}>
                    {eligibleOutcomes[request.kind].map(code => <option key={code} value={code}>{outcomes[code]}</option>)}
                </SelectField>
            </Field>
            <ReferenceField name="decision" label="Реквизиты решения или выполненного действия" />
            <ReferenceField name="reply" label="Реквизиты отправленного ответа" />
            <p className="sm:col-span-2 text-muted-foreground">Укажите реквизиты проверки каждого места хранения. Документы проверки храните в утверждённом канале оператора.</p>
            {Object.entries(locations).map(([code, label]) => <ReferenceField key={code} name={code} label={label} />)}
        </ReferenceForm>
        </>
    );
}

function ReferenceForm({ children, action, onSave, onCancel }: { children: ReactNode; action: string; onSave: (data: FormData) => Promise<void>; onCancel?: () => void }) {
    const [pending, setPending] = useState(false);
    const [error, setError] = useState<unknown>();
    async function submit(event: FormEvent<HTMLFormElement>) {
        event.preventDefault();
        if (pending) return;
        const form = event.currentTarget;
        setPending(true);
        setError(undefined);
        try {
            await onSave(new FormData(form));
            form.reset();
        } catch (failure) {
            setError(failure);
        } finally {
            setPending(false);
        }
    }

    return (
        <form className="grid gap-3 sm:grid-cols-2" onSubmit={event => void submit(event)} autoComplete="off">
            <div className="sm:col-span-2"><ErrorBanner error={error} /></div>
            {children}
            <div className="flex gap-2 sm:col-span-2">
                <Button type="submit" pending={pending}>{action}</Button>
                {onCancel && <Button type="button" variant="outline" onClick={onCancel}>Отмена</Button>}
            </div>
        </form>
    );
}

function ReferenceField({ name, label, type = "text", maxLength = 120, defaultValue }: { name: string; label: string; type?: string; maxLength?: number; defaultValue?: string }) {
    const id = `rights-${name}`;
    return <Field label={label} htmlFor={id}><Input id={id} name={name} type={type} required maxLength={maxLength} defaultValue={defaultValue} /></Field>;
}

function value(data: FormData, name: string): string {
    return String(data.get(name) ?? "").trim();
}
