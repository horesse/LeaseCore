import { EditDrawer } from "@/components/common/modal";
import * as React from "react";
import { useToast } from "@/components/ui/notification";
import { useAccessRoleGet } from "@/api/generated/access/access";
import { ApiError } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { today } from "@/lib/format";
import { isWorking, shortName, unitLabel, useEmployees } from "@/features/structure/api";
import { useAccessMutations, useOrgUnits, usePermissionCatalog, useRoles } from "./api";
import { ChoiceCard, Note } from "@/components/common/detail-ui";

/**
 * Design A8 «Назначить роль»: a role for an employee in a unit (with the units below or not) or in the whole company,
 * from a day and maybe to a day, on a basis (an order, a substitution). A role with a company permission holds only
 * for the whole company.
 */
export function AssignDialog({ open, onClose, employee }: { open: boolean; onClose: () => void; employee?: { id: number; name: string } }) {
    const toast = useToast();
    const { assign } = useAccessMutations();
    const roles = useRoles();
    const units = useOrgUnits();
    const employees = useEmployees();
    const catalog = usePermissionCatalog();
    const [employeeId, setEmployeeId] = React.useState("");
    const [roleId, setRoleId] = React.useState("");
    const [company, setCompany] = React.useState(false);
    const [unitId, setUnitId] = React.useState("");
    const [children, setChildren] = React.useState(true);
    const [from, setFrom] = React.useState<string | null>(today());
    const [to, setTo] = React.useState<string | null>(null);
    const [basis, setBasis] = React.useState("");

    const assignable = (roles.data ?? []).filter((r) => r.code !== "base");
    const role = assignable.find((r) => String(r.id) === roleId);
    const details = useAccessRoleGet(role?.id ?? 0, { query: { enabled: !!role } });
    const staff = (employees.data ?? []).filter(isWorking);
    const person = employee ?? (staff.find((e) => String(e.id) === employeeId) && { id: Number(employeeId), name: staff.find((e) => String(e.id) === employeeId)!.fullName });
    const all = units.data ?? [];
    const unit = all.find((u) => String(u.id) === unitId);

    React.useEffect(() => {
        if (!open) return;
        setEmployeeId(employee ? String(employee.id) : "");
        setRoleId("");
        setCompany(false);
        setUnitId("");
        setChildren(true);
        setFrom(today());
        setTo(null);
        setBasis("");
        assign.reset();
    }, [open]);

    // The employee's own unit is where a role is given most often.
    React.useEffect(() => {
        const own = staff.find((e) => String(e.id) === employeeId);
        if (open && own && !unitId) setUnitId(String(own.unitId));
    }, [employeeId, open, employees.data]);

    React.useEffect(() => {
        if (role?.companyOnly) setCompany(true);
    }, [role?.id]);

    const where = company ? "во всей компании" : unit ? `в «${unit.name}»${children && all.some((u) => u.parentId === unit.id) ? " и ниже" : ""}` : "";
    const labels = (details.data?.permissions ?? []).map((p) => catalog.data?.permissions.find((c) => c.code === p)?.label.toLowerCase() ?? p);
    const ready = !!person && !!role && (company || !!unit) && !!from && basis.trim().length > 0 && (!to || to >= from);
    const errors = assign.error instanceof ApiError ? assign.error.fieldErrors : {};

    const submit = () => {
        if (!ready) return;
        assign.mutate(
            {
                data: {
                    employeeId: person.id,
                    roleId: role.id,
                    unitId: company ? null : unit!.id,
                    includeChildren: company || children,
                    startsOn: from!,
                    endsOn: to,
                    basis: basis.trim(),
                },
            },
            { onSuccess: () => (toast.success(`${shortName(person.name)}: роль «${role.name}» назначена`), onClose()) },
        );
    };

    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            size="card"
            title="Назначить роль"
            onSubmit={submit}
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={assign.isPending} disabled={!ready}>
                        Назначить
                    </Button>
                </>
            }
        >
            <ErrorBanner error={assign.error instanceof ApiError && assign.error.status === 400 ? null : assign.error} />
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="Сотрудник" htmlFor="assign-employee">
                    {employee ? (
                        <Input id="assign-employee" readOnly value={shortName(employee.name)} />
                    ) : (
                        <SelectField id="assign-employee" value={employeeId} onChange={(selection) => (setEmployeeId(selection), setUnitId(""))}>
                            <option value="">Выберите сотрудника</option>
                            {staff.map((e) => (
                                <option key={e.id} value={e.id}>
                                    {e.personnelNumber} – {shortName(e.fullName)}
                                </option>
                            ))}
                        </SelectField>
                    )}
                </Field>
                <Field label="Роль" htmlFor="assign-role" error={errors.roleId}>
                    <SelectField id="assign-role" value={roleId} onChange={(selection) => setRoleId(selection)}>
                        <option value="">Выберите роль</option>
                        {assignable.map((r) => (
                            <option key={r.id} value={r.id}>
                                {r.name}
                                {r.companyOnly ? " · вся компания" : ""}
                            </option>
                        ))}
                    </SelectField>
                </Field>
            </div>
            <fieldset className="flex flex-col gap-2">
                <legend className="mb-2 text-[13px] text-muted-foreground">Где действует</legend>
                <div className="grid grid-cols-2 gap-3.5">
                    <ChoiceCard
                        name="assign-where"
                        checked={!company}
                        onSelect={() => !role?.companyOnly && setCompany(false)}
                        className={role?.companyOnly ? "pointer-events-none opacity-50" : "items-center"}
                    >
                        <span className="flex items-center gap-1.5">
                            Подразделение:
                            <SelectField
                                dense
                                aria-label="Подразделение"
                                className="h-7 max-w-[220px] border-0 bg-transparent px-1 font-semibold shadow-none"
                                value={unitId}
                                onChange={(selection) => (setUnitId(selection), setCompany(false))}
                            >
                                <option value="">выберите</option>
                                {all.map((u) => (
                                    <option key={u.id} value={u.id}>
                                        {unitLabel(u, all) || u.name}
                                    </option>
                                ))}
                            </SelectField>
                        </span>
                    </ChoiceCard>
                    <ChoiceCard name="assign-where" checked={company} onSelect={() => setCompany(true)} className="items-center">
                        Вся компания
                    </ChoiceCard>
                </div>
                {!company && (
                    <label className="mt-1 flex items-center gap-2 text-[13px]">
                        <Checkbox checked={children} onCheckedChange={(v) => setChildren(v === true)} />
                        Включая дочерние отделы
                    </label>
                )}
                {role?.companyOnly && <span className="text-xs text-muted-foreground">В роли есть разрешения всей компании: она назначается только на всю компанию.</span>}
            </fieldset>
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="С" htmlFor="assign-from" error={errors.startsOn}>
                    <DateInput id="assign-from" className="w-full" value={from} onValueChange={setFrom} />
                </Field>
                <Field label="До" htmlFor="assign-to" hint="Пусто — бессрочно" error={errors.endsOn ?? (to && from && to < from ? "Не раньше даты начала" : null)}>
                    <DateInput id="assign-to" className="w-full" value={to} onValueChange={setTo} />
                </Field>
            </div>
            <Field label="Основание" htmlFor="assign-basis" error={errors.basis}>
                <Input id="assign-basis" placeholder="Приказ, замещение, запрос" value={basis} onChange={(e) => setBasis(e.target.value)} />
            </Field>
            {person && role && where && labels.length > 0 && (
                <Note>
                    {shortName(person.name)} получит {where}: {labels.join(", ")}.
                    {!details.data?.permissions.includes("party.pii") && " Персональные данные будут скрыты."}
                </Note>
            )}
        </EditDrawer>
    );
}
