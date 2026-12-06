import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import * as React from "react";
import type { PartyRole, PartyVersionDto as PartyVersion } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { cn } from "@/lib/utils";
import { complianceLabels } from "./compliance";
import { contactKindLabels, roleLabel } from "./api";

const pathLabels: Record<string, string> = {
    DisplayName: "Наименование",
    Unp: "УНП",
    Roles: "Роли",
    Contacts: "Контакты",
    Addresses: "Адреса",
    BankAccounts: "Банковские счета",
    Compliance: "Комплаенс",
    "Person.LastName": "Фамилия",
    "Person.FirstName": "Имя",
    "Person.MiddleName": "Отчество",
    "Person.BirthDate": "Дата рождения",
    "Person.DocumentType": "Тип документа",
    "Person.DocumentNumber": "Номер документа",
    "Organization.Name": "Наименование",
    "Organization.LegalForm": "ОПФ",
    "Organization.HeadName": "Руководитель",
    "Organization.HeadPosition": "Должность руководителя",
    "Organization.HeadBasis": "Основание полномочий",
    "Organization.ShortName": "Краткое наименование",
    "Organization.RegisteredOn": "Дата регистрации",
    "Organization.Registrar": "Регистрирующий орган",
    "Organization.Activity": "Вид деятельности",
    ManagerId: "Ответственный",
    Client: "Данные клиента",
    Partner: "Данные партнёра",
    OwnerUnitId: "Подразделение",
    OwnerUnitPath: "Подразделение",
};

const label = (path: string) => pathLabels[path] ?? path;

/** One item of a list field as a line: a role, a contact, an address, an account. */
function item(value: unknown): string {
    if (!value || typeof value !== "object") return String(value ?? EMPTY);
    const v = value as Record<string, unknown>;
    if ("partnerKind" in v) return roleLabel(v as unknown as PartyRole);
    if ("iban" in v) return `${v.iban} ${v.currencyCode ?? ""}`.trim();
    if ("city" in v) return [v.postalCode, v.city, v.line].filter(Boolean).join(", ");
    if ("value" in v) return `${contactKindLabels[v.kind as "Phone" | "Email" | "Website"] ?? ""} ${v.value}`.trim();
    return "изменено";
}

export function show(path: string, value: unknown): string {
    if (value === null || value === undefined || value === "") return EMPTY;
    if (path === "Compliance" && typeof value === "string" && value in complianceLabels) return complianceLabels[value as keyof typeof complianceLabels];
    if (typeof value === "string") return /^\d{4}-\d{2}-\d{2}$/.test(value) ? formatDate(value) : value;
    if (Array.isArray(value)) return value.length === 0 ? EMPTY : value.map(item).join("; ");
    return typeof value === "object" ? item(value) : String(value);
}

/** «Контакты, руководитель»: what a version changed, in one line. */
export function describeChange(version: PartyVersion, first: boolean): string {
    if (first) return "Создано";
    const fields = [...new Set(version.changes.filter((c) => c.path !== "DisplayName" && c.path !== "OwnerUnitPath").map((c) => label(c.path)))];
    if (fields.length === 0) return "Без изменений полей";
    if (fields.length === 1 && version.changes.length === 1) {
        const c = version.changes[0];
        if (c.path === "Compliance") return `Комплаенс: ${show(c.path, c.oldValue)} → ${show(c.path, c.newValue)}`;
    }
    const text = fields.join(", ").toLowerCase();
    return text.charAt(0).toUpperCase() + text.slice(1);
}

/** The end of a local day as a moment: «карточка на дату» shows what was stored by the end of that day. */
function endOfDay(date: string): string {
    const [y, m, d] = date.split("-").map(Number);
    return new Date(y, m - 1, d, 23, 59, 59, 999).toISOString();
}

/**
 * PER-4 (design P3History): the versions as a timeline, the selected one as «было / стало», and the card as of a
 * version or a date (Hindsight AsOf). History is never deleted.
 */
export function HistoryTab({ versions, loading, onOpen }: { versions?: PartyVersion[]; loading: boolean; onOpen: (asOf: string) => void }) {
    const [selected, setSelected] = React.useState(0);
    const [date, setDate] = React.useState<string | null>(null);
    if (loading || !versions) return <Skeleton className="h-60" />;
    if (versions.length === 0) return <p className="text-[13px] text-muted-foreground">Изменений нет</p>;
    const index = Math.min(selected, versions.length - 1);
    const version = versions[index];
    const creation = index === versions.length - 1;
    const rows = creation ? [] : version.changes.filter((c) => c.path !== "OwnerUnitPath");

    return (
        <div className="flex items-start gap-6">
            <div className="flex w-[360px] shrink-0 flex-col gap-3">
                <form
                    className="flex items-center gap-2 text-[13px]"
                    onSubmit={(e) => {
                        e.preventDefault();
                        if (date) onOpen(endOfDay(date));
                    }}
                >
                    <label htmlFor="party-as-of" className="font-medium">
                        Карточка на дату
                    </label>
                    <DateInput id="party-as-of" className="h-8 w-32 text-[13px]" placeholder="ДД.ММ.ГГГГ" value={date} onValueChange={setDate} />
                    <Button type="submit" variant="outline" size="sm" disabled={!date}>
                        Показать
                    </Button>
                </form>
                <ol aria-label="Версии" className="flex flex-col">
                    {versions.map((v, i) => (
                        <li key={v.validFrom} className="flex gap-3">
                            <div className="flex w-3 shrink-0 flex-col items-center">
                                <span className={cn("mt-3.5 size-2.5 shrink-0 ", i === index ? "bg-zinc-900" : "border-2 border-zinc-300 bg-background")} />
                                {i < versions.length - 1 && <span className="w-px grow bg-zinc-200" />}
                            </div>
                            <button
                                type="button"
                                aria-pressed={i === index}
                                onClick={() => setSelected(i)}
                                className={cn(
                                    "mb-2 flex grow flex-col gap-0.5  border px-3 py-2.5 text-left",
                                    i === index ? "border-zinc-400 bg-zinc-50" : "border-zinc-200 bg-background hover:border-zinc-300",
                                )}
                            >
                                <span className="flex justify-between gap-2">
                                    <span className="tabular text-[13px] font-medium">{formatMoment(v.validFrom)}</span>
                                    {i === 0 ? (
                                        <span className="bg-zinc-100 px-1.5 text-[11px] text-zinc-600">текущая</span>
                                    ) : i === versions.length - 1 ? (
                                        <span className="bg-zinc-100 px-1.5 text-[11px] text-zinc-600">создание</span>
                                    ) : null}
                                </span>
                                <span className="text-xs text-muted-foreground">{v.changedByName ?? v.changedBy ?? "система"}</span>
                                <span className="text-[13px] text-zinc-700">{describeChange(v, i === versions.length - 1)}</span>
                            </button>
                        </li>
                    ))}
                </ol>
            </div>
            <section aria-label="Изменения версии" className="flex min-w-0 grow flex-col border bg-card">
                <div className="flex items-center justify-between border-b px-5 py-4">
                    <div className="flex flex-col gap-0.5">
                        <h2 className="text-[15px] font-semibold">
                            {creation ? "Создание" : "Изменения"} {formatMoment(version.validFrom)}
                        </h2>
                        <span className="text-[13px] text-muted-foreground">{version.changedByName ?? version.changedBy ?? "система"}</span>
                        {(version.effectiveFrom || version.changeReason) && (
                            <span className="text-[13px] text-zinc-700" data-testid="history-basis">
                                {version.effectiveFrom && <>Действует с {formatDate(version.effectiveFrom)}</>}
                                {version.effectiveFrom && version.changeReason && " · "}
                                {version.changeReason && <>Основание: {version.changeReason}</>}
                            </span>
                        )}
                    </div>
                    <Button variant="outline" size="sm" onClick={() => onOpen(version.validFrom)}>
                        Открыть карточку на этот момент
                    </Button>
                </div>
                {creation ? (
                    <p className="px-5 py-4 text-[13px] text-zinc-700">Лицо создано: «{version.displayName}». Все поля этой версии видны в карточке на этот момент.</p>
                ) : rows.length === 0 ? (
                    <p className="px-5 py-4 text-[13px] text-muted-foreground">Поля не менялись</p>
                ) : (
                    <Table className="w-full border-collapse text-[13px]" data-testid="history-diff">
                        <TableHeader>
                            <TableRow className="h-[38px] border-b bg-zinc-50 text-left text-muted-foreground">
                                <TableHead className="w-[200px] px-5 font-medium">Поле</TableHead>
                                <TableHead className="px-2 font-medium">Было</TableHead>
                                <TableHead className="px-2 pr-5 font-medium">Стало</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rows.map((c) => {
                                const old = show(c.path, c.oldValue);
                                return (
                                    <TableRow key={c.path} className="border-b border-zinc-100 last:border-0">
                                        <TableCell className="px-5 py-2.5 text-zinc-700">{label(c.path)}</TableCell>
                                        <TableCell className="px-2 py-2.5">
                                            {old === EMPTY ? <span className="text-zinc-400">{EMPTY}</span> : <span className="bg-red-50 px-1.5 py-0.5 text-red-800 line-through">{old}</span>}
                                        </TableCell>
                                        <TableCell className="px-2 py-2.5 pr-5">
                                            <span className="bg-green-50 px-1.5 py-0.5 text-green-800">{show(c.path, c.newValue)}</span>
                                        </TableCell>
                                    </TableRow>
                                );
                            })}
                        </TableBody>
                    </Table>
                )}
                <div className="border-t px-5 py-3 text-xs text-muted-foreground">История хранится полностью: удалить версию нельзя.</div>
            </section>
        </div>
    );
}
