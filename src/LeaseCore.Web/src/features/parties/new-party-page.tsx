import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { AlertCircle, CheckCircle2 } from "lucide-react";
import { usePartyCheckDuplicate } from "@/api/generated/parties/parties";
import type { PartyKind } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs } from "@/components/common/page";
import { Roles, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { roleLabel } from "./api";
import { PartyForm, useNames, type PartySeed } from "./party-form";

const kinds: { kind: PartyKind; label: string; hint: string }[] = [
    { kind: "Individual", label: "Физлицо", hint: "ФИО, дата рождения, документ. Может быть работником" },
    { kind: "Entrepreneur", label: "ИП", hint: "Физлицо с УНП" },
    { kind: "Organization", label: "Юрлицо", hint: "Наименование, ОПФ, руководитель, УНП" },
];

const unpPattern = /^[0-9A-Z]{9}$/;

/**
 * PER-1, PER-5 (design P4Create): a new party in three steps. Who it is; then its UNP or document is checked for a
 * duplicate before anything else is typed; only a new party opens the requisites.
 */
export function NewPartyPage() {
    const navigate = useNavigate();
    const { kind: kindParam } = useSearch({ from: "/parties/new" }) as { kind?: string };
    const kind: PartyKind = kindParam === "Individual" || kindParam === "Entrepreneur" ? kindParam : "Organization";
    const { has } = useSession();
    const documents = useNames("document-types");

    const [unp, setUnp] = React.useState("");
    const [documentType, setDocumentType] = React.useState("passport");
    const [documentNumber, setDocumentNumber] = React.useState("");
    // PER-5: is there a party with this UNP or document, before the rest of the card is filled in.
    const check = usePartyCheckDuplicate();
    const [seed, setSeed] = React.useState<PartySeed | null>(null);

    const byDocument = kind === "Individual";
    const value = byDocument ? documentNumber.trim().toUpperCase() : unp.trim().toUpperCase();
    const valid = byDocument ? value.length >= 5 : unpPattern.test(value);

    const pickKind = (k: PartyKind) => {
        check.reset();
        setSeed(null);
        void navigate({ to: "/parties/new", search: { kind: k } as never, replace: true });
    };
    // Any change to the identifier invalidates the previous answer.
    const edit = (apply: () => void) => {
        apply();
        check.reset();
        setSeed(null);
    };
    const runCheck = (e: React.FormEvent) => {
        e.preventDefault();
        if (!valid) return;
        const body = byDocument ? { unp: null, documentType, documentNumber: value } : { unp: value, documentType: null, documentNumber: null };
        check.mutate({ data: body }, {
            onSuccess: (result) => {
                if (!result.exists) setSeed({ kind, unp: body.unp, documentType: body.documentType, documentNumber: body.documentNumber });
            },
        });
    };
    const duplicate = check.data?.exists ? check.data : null;
    const idTitle = byDocument ? "Документ" : "УНП";

    return (
        <>
            <Breadcrumbs items={[{ label: "Данные" }, { label: "Лица", to: "/parties" }, { label: "Новое лицо" }]} />
            <div className="flex grow justify-center px-8 pt-6">
                <div className="flex w-[760px] flex-col gap-6">
                    <h1 className="text-[22px] font-semibold tracking-tight">Новое лицо</h1>

                    <section className="flex flex-col gap-2.5" aria-labelledby="step-kind">
                        <h2 id="step-kind" className="text-sm font-semibold">
                            <span className="mr-2 text-zinc-400">1</span>Кто это
                        </h2>
                        <div role="radiogroup" aria-label="Тип лица" className="grid grid-cols-3 gap-2.5">
                            {kinds.map((k) => (
                                <button
                                    key={k.kind}
                                    type="button"
                                    role="radio"
                                    aria-checked={kind === k.kind}
                                    onClick={() => pickKind(k.kind)}
                                    className={cn(
                                        "flex flex-col items-start gap-1 rounded-[10px] border bg-background px-4 py-3.5 text-left",
                                        kind === k.kind ? "border-zinc-900 ring-1 ring-zinc-900" : "border-zinc-200 hover:border-zinc-300",
                                    )}
                                >
                                    <span className="text-sm font-semibold">{k.label}</span>
                                    <span className="text-xs leading-snug text-muted-foreground">{k.hint}</span>
                                </button>
                            ))}
                        </div>
                    </section>

                    <section className="flex flex-col gap-2.5" aria-labelledby="step-id">
                        <h2 id="step-id" className="text-sm font-semibold">
                            <span className="mr-2 text-zinc-400">2</span>
                            {idTitle}
                        </h2>
                        <form onSubmit={runCheck} className="flex items-center gap-2">
                            {byDocument && (
                                <NativeSelect aria-label="Тип документа" className="w-48" value={documentType} onChange={(e) => edit(() => setDocumentType(e.target.value))}>
                                    {documents.entries.map((x) => (
                                        <option key={x.code} value={x.code}>
                                            {x.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            )}
                            <Input
                                aria-label={byDocument ? "Номер документа" : "УНП"}
                                className="h-10 w-64 font-mono text-[15px]"
                                value={byDocument ? documentNumber : unp}
                                onChange={(e) => edit(() => (byDocument ? setDocumentNumber : setUnp)(e.target.value.toUpperCase()))}
                            />
                            <Button type="submit" variant="outline" disabled={!valid} pending={check.isPending}>
                                Проверить
                            </Button>
                            <span className="text-[13px] text-muted-foreground">Проверим, нет ли такого лица, прежде чем заполнять остальное</span>
                        </form>
                        {!byDocument && value.length > 0 && !valid && <span className="text-xs text-muted-foreground">УНП: 9 цифр или латинских заглавных букв</span>}
                        <ErrorBanner error={check.error} />
                        {duplicate && (
                            <div role="alert" className="flex gap-3 rounded-lg border border-orange-200 bg-orange-50 px-4 py-3.5">
                                <AlertCircle className="mt-0.5 size-4 shrink-0 text-orange-700" aria-hidden />
                                <div className="flex grow flex-col gap-2.5">
                                    <div className="flex flex-col gap-0.5 text-orange-950">
                                        <span className="text-sm font-medium">Это лицо уже есть</span>
                                        <span className="text-[13px]">
                                            {duplicate.partyId
                                                ? `${duplicate.displayName} · ${duplicate.servingUnitName}${duplicate.roles?.length ? ` · роли: ${duplicate.roles.map((r) => roleLabel(r).toLowerCase()).join(", ")}` : ""}.`
                                                : `Его обслуживает подразделение «${duplicate.servingUnitName}»: карточка вам не видна, обратитесь туда.`}{" "}
                                            Второе лицо с тем же {byDocument ? "документом" : "УНП"} создать нельзя.
                                        </span>
                                    </div>
                                    {duplicate.partyId && (
                                        <div className="flex gap-2">
                                            <Button asChild size="sm">
                                                <Link to="/parties/$partyId" params={{ partyId: String(duplicate.partyId) }}>
                                                    Открыть карточку
                                                </Link>
                                            </Button>
                                            {has(Roles.DealManager) && has(Roles.PiiRead) && (
                                                <Button asChild size="sm" variant="outline" className="border-orange-300">
                                                    <Link to="/parties/$partyId" params={{ partyId: String(duplicate.partyId) }} search={{ edit: true } as never}>
                                                        Добавить роль
                                                    </Link>
                                                </Button>
                                            )}
                                        </div>
                                    )}
                                </div>
                            </div>
                        )}
                        {seed && (
                            <p role="status" className="flex items-center gap-2 text-[13px] text-green-800">
                                <CheckCircle2 className="size-4" aria-hidden />
                                Такого лица нет, можно заполнять
                            </p>
                        )}
                    </section>

                    <section className="flex flex-col gap-2.5" aria-labelledby="step-details" aria-disabled={!seed}>
                        <h2 id="step-details" className={cn("text-sm font-semibold", !seed && "opacity-45")}>
                            <span className="mr-2 text-zinc-400">3</span>Реквизиты, роли и контакты
                        </h2>
                        {seed ? (
                            <PartyForm
                                key={`${seed.kind}-${seed.unp}-${seed.documentNumber}`}
                                initial={null}
                                seed={seed}
                                onCancel={() => void navigate({ to: "/parties" })}
                                onSaved={(p) => void navigate({ to: "/parties/$partyId", params: { partyId: String(p.id) } })}
                            />
                        ) : (
                            <>
                                <div aria-hidden className="grid grid-cols-2 gap-3 rounded-lg border border-dashed border-zinc-300 p-5 opacity-45">
                                    {[0, 1, 2, 3].map((i) => (
                                        <div key={i} className="h-9 rounded-lg bg-zinc-100" />
                                    ))}
                                </div>
                                <span className="text-[13px] text-muted-foreground">Откроется, когда проверка покажет, что лицо новое</span>
                            </>
                        )}
                    </section>
                </div>
            </div>
        </>
    );
}
