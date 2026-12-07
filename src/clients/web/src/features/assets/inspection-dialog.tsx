import { useId, useRef, useState } from "react";
import { useMutation } from "@tanstack/react-query";
import { api } from "@/api/client";
import { getAssetRecordInspectionUrl } from "@/api/generated/leasing-assets/leasing-assets";
import type { AssetInspectionMode, InspectionChecklist, InspectionPhotoView, InspectionReason, LeasedAssetRow, LeasedAssetView } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Modal } from "@/components/common/modal";
import { NumberInput } from "@/components/common/number-input";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Textarea } from "@/components/ui/textarea";
import { today } from "@/lib/format";

export const inspectionReasons: Record<InspectionReason, string> = {
    Handover: "Передача клиенту", Scheduled: "Плановый осмотр", Return: "Возврат или изъятие",
};
export const inspectionPhotoNames: Record<InspectionPhotoView, string> = {
    Front: "Перед", Rear: "Задняя часть", Interior: "Салон", Odometer: "Одометр", Overall: "Общий вид",
};
const maxPhotoSize = 5 * 1024 * 1024;

const checks = [
    { key: "exteriorIntact", label: "Кузов и стёкла", yes: "В порядке", no: "Есть повреждения" },
    { key: "interiorIntact", label: "Салон", yes: "В порядке", no: "Есть повреждения" },
    { key: "serialMatches", label: "VIN и номера совпадают", yes: "Да", no: "Нет" },
    { key: "usedAsIntended", label: "Используется по назначению", yes: "Да", no: "Вопрос" },
] as const;

export function InspectionDialog({ asset, mode, onClose }: { asset: LeasedAssetRow; mode: AssetInspectionMode; onClose: () => void }) {
    const vehicle = mode === "Vehicle";
    const id = useId();
    const [on, setOn] = useState<string | null>(today());
    const [location, setLocation] = useState(asset.location ?? "");
    const [mileage, setMileage] = useState<number | null>(null);
    const [note, setNote] = useState("");
    const [checklist, setChecklist] = useState<InspectionChecklist>({
        reason: "Scheduled", exteriorIntact: null, interiorIntact: null, serialMatches: null, usedAsIntended: null,
    });
    const [files, setFiles] = useState<Partial<Record<InspectionPhotoView, File>>>({});
    const slots = (Object.entries(inspectionPhotoNames) as [InspectionPhotoView, string][]).filter(([view]) => vehicle === (view !== "Overall"));
    const fields = vehicle ? checks : [
        { ...checks[0], label: "Внешнее состояние" },
        checks[3],
    ];
    const ready = !!on && !!location.trim() && (mileage === null || (Number.isInteger(mileage) && mileage >= 0))
        && fields.every(({ key }) => checklist[key] != null)
        && slots.every(([view]) => {
            const file = files[view];
            return file ? file.size <= maxPhotoSize : !vehicle;
        });
    const invalidate = useInvalidate();
    const save = useMutation({
        mutationFn: () => {
            const body = new FormData();
            body.append("inspection", JSON.stringify({ on, location, mileage, note, checklist }));
            for (const [view] of slots) {
                const file = files[view];
                if (file) body.append(view, file);
            }
            return api<LeasedAssetView>(getAssetRecordInspectionUrl(asset.contractId, asset.index), { method: "POST", body });
        },
        onSuccess: () => { void invalidate("/api/leasing-assets"); onClose(); },
    });

    return <Modal open onClose={() => !save.isPending && onClose()} size="wide" title="Записать осмотр" onSubmit={() => { if (ready) save.mutate(); }}
        description={`${asset.assetType} · ${asset.identifier ?? asset.contractNumber} · ${asset.clientName}`}
        footer={<><Button type="button" variant="outline" disabled={save.isPending} onClick={onClose}>Отмена</Button>
            <Button type="submit" pending={save.isPending} disabled={!ready}>Сохранить осмотр</Button></>}>
        <ErrorBanner error={save.error} />
        <div className="grid grid-cols-2 gap-3">
            <Field label="Повод" htmlFor={`${id}-reason`}><SelectField id={`${id}-reason`} value={checklist.reason}
                onChange={(value) => setChecklist((current) => ({ ...current, reason: value as InspectionReason }))}>
                {Object.entries(inspectionReasons).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
            </SelectField></Field>
            <Field label="Дата" htmlFor={`${id}-on`}><DateInput id={`${id}-on`} required value={on} onValueChange={setOn} /></Field>
            <Field label="Место осмотра" htmlFor={`${id}-location`}><Input id={`${id}-location`} required value={location} maxLength={350}
                onChange={(e) => setLocation(e.target.value)} /></Field>
            {vehicle && <Field label="Пробег, км" htmlFor={`${id}-mileage`}><NumberInput id={`${id}-mileage`} value={mileage} onValueChange={setMileage} /></Field>}
            {fields.map(({ key, label, yes, no }) => <Field key={key} label={label} htmlFor={`${id}-${key}`}>
                <SelectField id={`${id}-${key}`} value={checklist[key] == null ? "" : String(checklist[key])}
                    onChange={(value) => setChecklist((current) => ({ ...current, [key]: value === "" ? null : value === "true" }))}>
                    <option value="">Выберите</option><option value="true">{yes}</option><option value="false">{no}</option>
                </SelectField>
            </Field>)}
        </div>
        <fieldset className="grid grid-cols-2 gap-3">
            <legend className="mb-1 font-medium">{vehicle ? `Фото · ${slots.filter(([view]) => files[view]).length} из ${slots.length}` : "Фото предмета"}</legend>
            {slots.map(([view, label]) => <InspectionPhotoField key={view} label={label} file={files[view]} required={vehicle}
                onSelect={(file) => setFiles((current) => ({ ...current, [view]: file }))} />)}
        </fieldset>
        <Field label="Что заметили" htmlFor={`${id}-note`}><Textarea id={`${id}-note`} maxLength={1500} value={note} onChange={(e) => setNote(e.target.value)} /></Field>
    </Modal>;
}

function InspectionPhotoField({ label, file, required, onSelect }: { label: string; file?: File; required: boolean; onSelect: (file: File) => void }) {
    const id = useId();
    const input = useRef<HTMLInputElement>(null);
    const action = file ? "Заменить фото" : "Выбрать фото";
    const filenameId = `${id}-filename`;

    return <div className="min-w-0">
        <input ref={input} className="hidden" type="file" accept="image/jpeg,image/png"
            onChange={(e) => {
                const selected = e.currentTarget.files?.[0];
                e.currentTarget.value = "";
                if (selected) onSelect(selected);
            }} />
        <Field label={required ? `${label} *` : label} htmlFor={id}
            error={file && file.size > maxPhotoSize ? "Фото должно быть не больше 5 МБ" : undefined}>
            <Button id={id} type="button" variant="outline" size="sm" className="self-start"
                aria-label={`${action} · ${label}`} aria-describedby={filenameId} onClick={() => input.current?.click()}>
                {action}
            </Button>
        </Field>
        <p id={filenameId} className="mt-1 truncate text-xs text-muted-foreground" aria-live="polite" title={file?.name}>
            {file?.name ?? "Файл не выбран"}
        </p>
    </div>;
}
