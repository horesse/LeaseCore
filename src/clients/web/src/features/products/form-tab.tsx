import { ArrowDown, ArrowUp, X } from "lucide-react";
import type { ApplicationFormOptions, FormSection, FormSectionSettings } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { SchemaForm } from "@/components/schema-form/schema-form";
import { cn } from "@/lib/utils";
import { typeLabels, useCharacteristics } from "@/features/catalog/api";
import { draftOf, sectionLabels, sectionNotes, useFormSchema, type Form } from "./api";
import type { EditorProps } from "./product-page";

const mandatory: FormSection[] = ["Client", "Items", "Terms"];
const optionalFields: Record<keyof ApplicationFormOptions, string> = {
    manufacturerSubsidy: "Субсидия производителя",
    monthlyInsurancePremium: "Страховой взнос в графике",
    bynSettlement: "Расчёты в BYN по курсу",
    leaseback: "Возвратный лизинг",
    collateral: "Залоги",
};

type Mode = "hidden" | "optional" | "required";

const modeLabels: Record<Mode, string> = { hidden: "Скрыта", optional: "Необязательна", required: "Обязательна" };

/**
 * One control for a section instead of a switch and a checkbox side by side (вне ТЗ): whether the manager sees it
 * and whether it must be filled are one choice of three.
 */
function SectionMode({ label, value, disabled, onChange }: { label: string; value: Mode; disabled: boolean; onChange: (mode: Mode) => void }) {
    return (
        <div role="radiogroup" aria-label={`Секция «${label}»`} className="flex shrink-0 gap-0.5 bg-zinc-100 p-0.5">
            {(Object.keys(modeLabels) as Mode[]).map((mode) => (
                <button
                    key={mode}
                    type="button"
                    role="radio"
                    aria-checked={value === mode}
                    disabled={disabled && value !== mode}
                    onClick={() => onChange(mode)}
                    className={cn(
                        "h-7 px-2 text-xs disabled:opacity-40",
                        value === mode ? (mode === "hidden" ? "bg-background text-muted-foreground " : "bg-background font-medium ") : "text-muted-foreground enabled:hover:text-foreground",
                        disabled && value === mode && "pointer-events-none",
                    )}
                >
                    {modeLabels[mode]}
                </button>
            ))}
        </div>
    );
}

/** PRD-2 form configurator with a live preview built from the PRD-5 schema (mockup «E2: конфигуратор формы»). */
export function FormTab({ version, value, onChange, readOnly, problems }: EditorProps) {
    const form = value.form;
    const characteristics = useCharacteristics();
    const schema = useFormSchema(version.id);
    const setForm = (patch: Partial<Form>) => onChange({ ...value, form: { ...form, ...patch } });
    const sections = [...form.sections].sort((a, b) => a.order - b.order);
    const saved = draftOf(version);
    const dirty = JSON.stringify(form) !== JSON.stringify(saved.form) || JSON.stringify(value.terms) !== JSON.stringify(saved.terms);

    const setSection = (section: FormSection, patch: Partial<FormSectionSettings>) =>
        setForm({ sections: form.sections.map((s) => (s.section === section ? { ...s, ...patch } : s)) });
    const move = (index: number, delta: number) => {
        const next = [...sections];
        const [item] = next.splice(index, 1);
        next.splice(index + delta, 0, item);
        setForm({ sections: next.map((s, i) => ({ ...s, order: i + 1 })) });
    };
    const extra = [...form.extraFields].sort((a, b) => a.order - b.order);
    const available = (characteristics.data ?? []).filter((c) => !form.extraFields.some((f) => f.characteristicId === c.id));

    return (
        <div className="grid grid-cols-[minmax(0,460px)_minmax(0,1fr)] gap-6">
            <div className="flex flex-col gap-2">
                <div className="flex items-baseline justify-between">
                    <h2 className="text-[15px] font-semibold">Секции формы</h2>
                    <span className="text-xs text-muted-foreground">Клиент, предметы и условия есть всегда</span>
                </div>
                {problems["form.sections"] && <p className="text-xs text-destructive">{problems["form.sections"].join(" ")}</p>}
                {sections.map((s, index) => {
                    const locked = mandatory.includes(s.section);
                    return (
                        <div key={s.section} className={cn("flex flex-col gap-3 border px-3.5 py-3", s.enabled ? "bg-card" : "bg-zinc-50")}>
                            <div className="flex items-center gap-2" data-testid={`section-${s.section}`}>
                                {!readOnly && (
                                    <div className="flex">
                                        <Button variant="ghost" size="icon" aria-label={`Выше: ${sectionLabels[s.section]}`} disabled={index === 0} onClick={() => move(index, -1)}>
                                            <ArrowUp />
                                        </Button>
                                        <Button
                                            variant="ghost"
                                            size="icon"
                                            aria-label={`Ниже: ${sectionLabels[s.section]}`}
                                            disabled={index === sections.length - 1}
                                            onClick={() => move(index, 1)}
                                        >
                                            <ArrowDown />
                                        </Button>
                                    </div>
                                )}
                                <div className="flex grow flex-col">
                                    <span className="text-sm font-medium">{sectionLabels[s.section]}</span>
                                    <span className="text-xs text-muted-foreground">
                                        {s.section === "Extra" ? `${extra.length} пол.` : sectionNotes[s.section]}
                                    </span>
                                </div>
                                <SectionMode
                                    label={sectionLabels[s.section]}
                                    value={!s.enabled ? "hidden" : s.required ? "required" : "optional"}
                                    disabled={readOnly || locked}
                                    onChange={(mode) => setSection(s.section, { enabled: mode !== "hidden", required: mode === "required" })}
                                />
                            </div>
                            {s.section === "Extra" && s.enabled && (
                                <div className="flex flex-col gap-2 border-t pt-3">
                                    {extra.map((f, i) => {
                                        const c = characteristics.data?.find((x) => x.id === f.characteristicId);
                                        return (
                                            <div key={f.characteristicId} className="flex items-center gap-2 text-[13px]">
                                                <span className="grow">
                                                    {c?.name ?? f.code} <span className="text-xs text-muted-foreground">{c ? typeLabels[c.type] : ""}</span>
                                                </span>
                                                <Input
                                                    aria-label={`Группа поля ${c?.name ?? f.code}`}
                                                    className="h-7 w-28 text-xs"
                                                    placeholder="Группа"
                                                    disabled={readOnly}
                                                    value={f.group ?? ""}
                                                    onChange={(e) =>
                                                        setForm({ extraFields: form.extraFields.map((x) => (x === f ? { ...x, group: e.target.value || null } : x)) })
                                                    }
                                                />
                                                <label className="flex items-center gap-1.5">
                                                    <Checkbox
                                                        checked={f.required}
                                                        disabled={readOnly}
                                                        onCheckedChange={(v) => setForm({ extraFields: form.extraFields.map((x) => (x === f ? { ...x, required: v === true } : x)) })}
                                                    />
                                                    обязательное
                                                </label>
                                                {!readOnly && (
                                                    <Button
                                                        variant="ghost"
                                                        size="icon"
                                                        aria-label={`Убрать поле ${c?.name ?? f.code}`}
                                                        onClick={() => setForm({ extraFields: form.extraFields.filter((x) => x !== f).map((x, j) => ({ ...x, order: j + 1 })) })}
                                                    >
                                                        <X />
                                                    </Button>
                                                )}
                                                {problems[`form.extraFields[${i}]`] && <span className="text-xs text-destructive">{problems[`form.extraFields[${i}]`].join(" ")}</span>}
                                            </div>
                                        );
                                    })}
                                    {!readOnly && (
                                        <SelectField
                                            aria-label="Поле из характеристик"
                                            value=""
                                            onChange={(selection) => {
                                                const c = available.find((x) => x.id === Number(selection));
                                                if (c)
                                                    setForm({
                                                        extraFields: [...form.extraFields, { characteristicId: c.id, code: c.code, order: form.extraFields.length + 1, required: false, group: null }],
                                                    });
                                            }}
                                        >
                                            <option value="">+ Поле из характеристик</option>
                                            {available.map((c) => (
                                                <option key={c.id} value={c.id}>
                                                    {c.name} ({typeLabels[c.type]})
                                                </option>
                                            ))}
                                        </SelectField>
                                    )}
                                </div>
                            )}
                        </div>
                    );
                })}
                <fieldset className="flex flex-col gap-2 border bg-card px-3.5 py-3">
                    <legend className="px-1 text-sm font-medium">Дополнительные условия сделки</legend>
                    {(Object.keys(optionalFields) as (keyof ApplicationFormOptions)[]).map((field) => <label key={field} className="flex items-center gap-2 text-sm">
                        <Checkbox checked={form.options[field] ?? true} disabled={readOnly}
                            onCheckedChange={(checked) => setForm({ options: { ...form.options, [field]: checked === true } })} />
                        {optionalFields[field]}
                    </label>)}
                </fieldset>
            </div>

            <div className="flex flex-col gap-3">
                <div className="flex items-baseline justify-between">
                    <h2 className="text-[15px] font-semibold">Предпросмотр заявления</h2>
                    <span className="text-xs text-muted-foreground">
                        {dirty ? "По сохранённому черновику: сохраните, чтобы увидеть правки" : "Строится из схемы формы, как у менеджера"}
                    </span>
                </div>
                {schema.error ? (
                    <ErrorBanner error={schema.error} />
                ) : schema.isLoading || !schema.data ? (
                    <Skeleton className="h-96" />
                ) : (
                    <div data-testid="form-preview">
                        <SchemaForm schema={schema.data} />
                    </div>
                )}
            </div>
        </div>
    );
}
