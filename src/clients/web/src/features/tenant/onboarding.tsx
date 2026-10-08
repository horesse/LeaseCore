import * as React from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { getOnboardingGetQueryKey, onboardingGet, useOnboardingComplete } from "@/api/generated/onboarding/onboarding";
import type { OnboardingDto } from "@/api/generated/model";
import { orNull } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NativeSelect } from "@/components/ui/native-select";

/** The system dictionary «document-types» (Reference): the administrator cannot read dictionaries before the card exists. */
const documentTypes = [
    ["passport", "Паспорт гражданина РБ"],
    ["id-card", "ID-карта"],
    ["residence-permit", "Вид на жительство"],
] as const;

/**
 * The first administrator of a new company (docs/platform.md): the platform invited them by name and e-mail; here they
 * add what it does not keep, and become an employee of the head office. Null when the account has no pending card.
 */
export function usePendingOnboarding(enabled: boolean) {
    return useQuery({
        queryKey: getOnboardingGetQueryKey(),
        queryFn: ({ signal }) => orNull(onboardingGet({ signal })),
        enabled,
        staleTime: Infinity,
    });
}

export function OnboardingForm({ pending }: { pending: OnboardingDto }) {
    const client = useQueryClient();
    const complete = useOnboardingComplete();
    const [middleName, setMiddleName] = React.useState(pending.middleName ?? "");
    const [birthDate, setBirthDate] = React.useState("");
    const [documentType, setDocumentType] = React.useState<string>(documentTypes[0][0]);
    const [documentNumber, setDocumentNumber] = React.useState("");
    const [position, setPosition] = React.useState("Директор");

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        complete.mutate(
            {
                data: {
                    middleName: middleName.trim() || null,
                    birthDate,
                    documentType,
                    documentNumber: documentNumber.trim().toUpperCase(),
                    position: position.trim(),
                },
            },
            // The session reads roles and the employee card anew: the app opens.
            { onSuccess: () => client.invalidateQueries() },
        );
    };

    return (
        <div className="flex grow items-start justify-center p-6 pt-16">
            <form onSubmit={submit} aria-labelledby="onboarding-title" className="flex w-[560px] max-w-full flex-col gap-5 rounded-xl border bg-card p-8 shadow-xs">
                <div className="flex flex-col gap-1.5">
                    <h1 id="onboarding-title" className="text-[22px] font-semibold tracking-tight">
                        Добро пожаловать в LeaseCore
                    </h1>
                    <p className="text-sm text-muted-foreground">
                        Вы первый администратор компании. Дополните свою карточку сотрудника: вы станете работником подразделения «{pending.unitName}» с
                        табельным номером {pending.personnelNumber}, а затем пригласите коллег.
                    </p>
                </div>
                <div className="grid grid-cols-2 gap-4">
                    <Field label="Фамилия">
                        <Input value={pending.lastName} disabled />
                    </Field>
                    <Field label="Имя">
                        <Input value={pending.firstName} disabled />
                    </Field>
                    <Field label="Отчество" htmlFor="onboarding-middle">
                        <Input id="onboarding-middle" value={middleName} onChange={(e) => setMiddleName(e.target.value)} />
                    </Field>
                    <Field label="Дата рождения" htmlFor="onboarding-birth">
                        <Input id="onboarding-birth" type="date" required value={birthDate} onChange={(e) => setBirthDate(e.target.value)} />
                    </Field>
                    <Field label="Документ" htmlFor="onboarding-document-type">
                        <NativeSelect id="onboarding-document-type" value={documentType} onChange={(e) => setDocumentType(e.target.value)}>
                            {documentTypes.map(([code, name]) => (
                                <option key={code} value={code}>
                                    {name}
                                </option>
                            ))}
                        </NativeSelect>
                    </Field>
                    <Field label="Номер документа" htmlFor="onboarding-document">
                        <Input id="onboarding-document" required value={documentNumber} onChange={(e) => setDocumentNumber(e.target.value)} />
                    </Field>
                    <div className="col-span-2">
                        <Field label="Должность" htmlFor="onboarding-position">
                            <Input id="onboarding-position" required value={position} onChange={(e) => setPosition(e.target.value)} />
                        </Field>
                    </div>
                </div>
                <ErrorBanner error={complete.error} />
                <div className="flex items-center justify-between gap-3">
                    <span className="text-xs text-muted-foreground">{pending.email}</span>
                    <Button type="submit" disabled={complete.isPending}>
                        Начать работу
                    </Button>
                </div>
            </form>
        </div>
    );
}

function Field({ label, htmlFor, children }: { label: string; htmlFor?: string; children: React.ReactNode }) {
    return (
        <div className="flex flex-col gap-1.5">
            <Label htmlFor={htmlFor}>{label}</Label>
            {children}
        </div>
    );
}
