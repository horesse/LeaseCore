import * as React from "react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { EmployeeDto as Employee, OrgUnitDto as OrgUnit } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Modal } from "@/components/common/modal";
import { today } from "@/lib/format";
import { Features, useSession } from "@/lib/session";
import { depthOf, isClosed, isWorking, shortName, useOrgUnitMutations, within } from "./api";

/** What the dialog opens for: a new unit under a parent, or an existing unit. */
export type UnitDialogTarget = { kind: "new"; parent: OrgUnit | null } | { kind: "edit"; unit: OrgUnit };

interface UnitForm {
    code: string;
    name: string;
    parentId: string;
    headId: string;
    validFrom: string | null;
    validTo: string | null;
}

/**
 * Design S6: one modal for a new unit («Новое подразделение», empty) and for editing one: code (fixed after creation),
 * name, the unit it belongs to (a change moves it, ORG-11), the head and the period it is active.
 */
export function UnitDialog({
    target,
    units,
    employees,
    onClose,
    onSaved,
}: {
    target: UnitDialogTarget | null;
    units: OrgUnit[];
    employees: Employee[];
    onClose: () => void;
    onSaved: (unit: OrgUnit) => void;
}) {
    const { hasFeature } = useSession();
    const { create, update, move } = useOrgUnitMutations();
    const unit = target?.kind === "edit" ? target.unit : null;
    const [form, setForm] = React.useState<UnitForm>({ code: "", name: "", parentId: "", headId: "", validFrom: today(), validTo: null });
    const set = (patch: Partial<UnitForm>) => setForm((f) => ({ ...f, ...patch }));
    const failed = create.error ?? update.error ?? move.error;
    const errors = failed instanceof ApiError ? failed.fieldErrors : {};
    const canMove = hasFeature(Features.OrgStructure);

    React.useEffect(() => {
        if (!target) return;
        create.reset();
        update.reset();
        move.reset();
        if (target.kind === "edit") {
            const u = target.unit;
            setForm({ code: u.code, name: u.name, parentId: u.parentId === null ? "" : String(u.parentId), headId: u.headEmployeeId ? String(u.headEmployeeId) : "", validFrom: u.validFrom, validTo: u.validTo });
        } else {
            setForm({ code: "", name: "", parentId: target.parent ? String(target.parent.id) : "", headId: "", validFrom: today(), validTo: null });
        }
    }, [target]);

    // Not into itself or its own subtree, and not into a closed unit.
    const parents = units.filter((u) => !isClosed(u) && (!unit || !within(u.path, unit.path)));
    const heads = employees.filter(isWorking).sort((a, b) => a.personnelNumber.localeCompare(b.personnelNumber));
    const isRoot = unit ? unit.parentId === null : target?.kind === "new" && target.parent === null;
    const pending = create.isPending || update.isPending || move.isPending;

    const submit = async () => {
        if (!target || !form.validFrom) return;
        const headEmployeeId = form.headId ? Number(form.headId) : null;
        try {
            if (target.kind === "new") {
                const created = await create.mutateAsync({
                    data: { parentId: form.parentId ? Number(form.parentId) : null, code: form.code.trim(), name: form.name.trim(), validFrom: form.validFrom, headEmployeeId },
                });
                toast.success(`Подразделение «${created.name}» создано`);
                onSaved(created);
            } else {
                const saved = await update.mutateAsync({ id: target.unit.id, data: { name: form.name.trim(), validFrom: form.validFrom, validTo: form.validTo, headEmployeeId } });
                if (form.parentId && Number(form.parentId) !== target.unit.parentId) {
                    await move.mutateAsync({ id: target.unit.id, data: { parentId: Number(form.parentId) } });
                    toast.success(`«${saved.name}» перенесено, пути записей пересчитываются`);
                } else {
                    toast.success(`Подразделение «${saved.name}» сохранено`);
                }
                onSaved(saved);
            }
            onClose();
        } catch {
            // The banner shows the reason.
        }
    };

    return (
        <Modal
            open={target !== null}
            onClose={onClose}
            size="card"
            title={unit ? unit.name : "Новое подразделение"}
            description={unit ? `Код ${unit.code} · действует с ${form.validFrom ? form.validFrom.split("-").reverse().join(".") : "…"}` : "Входит в дерево и сразу видно в структуре"}
            onSubmit={() => void submit()}
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={pending} disabled={!form.validFrom || !form.name.trim() || (!unit && !form.code.trim())}>
                        {unit ? "Сохранить" : "Создать"}
                    </Button>
                </>
            }
        >
            <ErrorBanner error={failed instanceof ApiError && failed.status === 400 ? null : failed} />
            <div className="grid grid-cols-2 gap-x-3.5 gap-y-4">
                <Field label="Код" htmlFor="unit-code" hint={unit ? "Код не меняется после создания" : "Латиница и цифры: часть пути в дереве"} error={errors.code}>
                    <Input
                        id="unit-code"
                        className="font-mono disabled:bg-zinc-50 disabled:opacity-100"
                        value={form.code}
                        disabled={!!unit}
                        onChange={(e) => set({ code: e.target.value.toLowerCase() })}
                    />
                </Field>
                <Field label="Название" htmlFor="unit-name" error={errors.name}>
                    <Input id="unit-name" value={form.name} onChange={(e) => set({ name: e.target.value })} autoFocus />
                </Field>
                <Field
                    label="Входит в"
                    htmlFor="unit-parent"
                    hint={isRoot ? "Головная организация ни во что не входит" : canMove ? "Перенос сохранит историю и права сотрудников" : "Перенос доступен с оргструктурой в тарифе"}
                >
                    <NativeSelect id="unit-parent" value={form.parentId} disabled={isRoot || (!!unit && !canMove)} onChange={(e) => set({ parentId: e.target.value })}>
                        {isRoot && <option value="">—</option>}
                        {parents.map((u) => (
                            <option key={u.id} value={u.id}>
                                {" ".repeat(depthOf(u))}
                                {u.name}
                            </option>
                        ))}
                    </NativeSelect>
                </Field>
                <Field label="Руководитель" htmlFor="unit-head" error={errors.headEmployeeId}>
                    <NativeSelect id="unit-head" value={form.headId} onChange={(e) => set({ headId: e.target.value })}>
                        <option value="">Не назначен</option>
                        {heads.map((e) => (
                            <option key={e.id} value={e.id}>
                                {e.personnelNumber} – {shortName(e.fullName)}
                            </option>
                        ))}
                    </NativeSelect>
                </Field>
                <Field label="Действует с" htmlFor="unit-from" error={form.validFrom ? errors.validFrom : "Введите дату в формате ДД.ММ.ГГГГ"}>
                    <DateInput id="unit-from" className="w-full" value={form.validFrom} onValueChange={(validFrom) => set({ validFrom })} />
                </Field>
                {unit && (
                    <Field
                        label="Действует по"
                        htmlFor="unit-to"
                        error={errors.validTo}
                        hint={isRoot ? "Головная организация действует бессрочно" : "Закрыть можно, когда в нём нет сотрудников и открытых дочерних"}
                    >
                        <DateInput id="unit-to" className="w-full" placeholder="бессрочно" value={form.validTo} disabled={isRoot} onValueChange={(validTo) => set({ validTo })} />
                    </Field>
                )}
            </div>
        </Modal>
    );
}
