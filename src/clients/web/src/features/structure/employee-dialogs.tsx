import { EditDrawer, Modal } from "@/components/common/modal";
import * as React from "react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import type { AssignmentRow, EmployeeDto as Employee, OrgUnitDto as OrgUnit } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { formatDate, today } from "@/lib/format";
import { useParties } from "@/features/parties/api";
import { addDays, isClosed, plural, shortName, unitLabel, useAccount, useEmployeeAccess, useEmployeeMutations, within } from "./api";

/** A role assignment still in force or still to start: what a transfer or a dismissal closes. */
const open = (a: AssignmentRow) => a.state === "Active" || a.state === "Upcoming";

/**
 * Design S7: the employee moves to another unit from a date, maybe with a new position. The roles held in units that
 * do not cover the new one close with the transfer; new ones are given in Администрирование.
 */
export function TransferDialog({ employee, units, onClose }: { employee: Employee | null; units: OrgUnit[]; onClose: () => void }) {
    const toast = useToast();
    const { transfer } = useEmployeeMutations();
    const access = useEmployeeAccess(employee?.id);
    const [unitId, setUnitId] = React.useState("");
    const [date, setDate] = React.useState<string | null>(today());
    const [position, setPosition] = React.useState("");
    const current = units.find((u) => u.id === employee?.unitId);
    const targets = units.filter((u) => u.id !== employee?.unitId && u.parentId !== null && !isClosed(u));
    const target = units.find((u) => String(u.id) === unitId);

    React.useEffect(() => {
        if (!employee) return;
        setUnitId(String(targets[0]?.id ?? ""));
        setDate(today());
        setPosition(employee.position);
        transfer.reset();
    }, [employee]);

    // ORG-19: a role stays only where its unit still covers the new one; one for the whole company stays always.
    const covers = (a: AssignmentRow, path: string) => {
        const unit = units.find((u) => u.id === a.unitId);
        return !unit || path === unit.path || (a.includeChildren && within(path, unit.path));
    };
    const closing = target ? (access.data?.assignments ?? []).filter((a) => open(a) && a.unitId !== null && !covers(a, target.path)) : [];

    const submit = () => {
        if (!employee || !target || !date) return;
        const next = position.trim();
        transfer.mutate(
            { id: employee.id, data: { unitId: target.id, date, position: next && next !== employee.position ? next : null, order: null } },
            { onSuccess: (x) => (toast.success(`${shortName(x.fullName)} переведён(а) в «${target.name}»`), onClose()) },
        );
    };

    return (
        <EditDrawer
            open={employee !== null}
            onClose={onClose}
            title="Перевести сотрудника"
            description={employee && current ? `${shortName(employee.fullName)} · сейчас ${unitLabel(current, units)}` : undefined}
            onSubmit={submit}
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={transfer.isPending} disabled={!target || !date || !position.trim()}>
                        Перевести
                    </Button>
                </>
            }
        >
            <ErrorBanner error={transfer.error instanceof ApiError && transfer.error.status === 400 ? null : transfer.error} />
            <Field label="В подразделение" htmlFor="transfer-unit">
                <SelectField id="transfer-unit" value={unitId} onChange={(selection) => setUnitId(selection)}>
                    {targets.map((u) => (
                        <option key={u.id} value={u.id}>
                            {unitLabel(u, units)}
                        </option>
                    ))}
                </SelectField>
            </Field>
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="С даты" htmlFor="transfer-date" hint="Не позже сегодняшнего дня">
                    <DateInput id="transfer-date" className="w-full" value={date} onValueChange={setDate} />
                </Field>
                <Field label="Новая должность" htmlFor="transfer-position">
                    <Input id="transfer-position" value={position} onChange={(e) => setPosition(e.target.value)} />
                </Field>
            </div>
            {closing.length > 0 && target && (
                <div role="status" className="border border-amber-200 bg-amber-50 px-3.5 py-3 text-[13px] leading-[1.45] text-amber-800">
                    С переводом {closing.length === 1 ? "закроется роль" : "закроются роли"}{" "}
                    {closing.map((a, i) => (
                        <React.Fragment key={a.id ?? i}>
                            {i > 0 && ", "}«{a.roleName}» ({a.where})
                        </React.Fragment>
                    ))}
                    . Новые роли назначает администратор в разделе «Администрирование».
                </div>
            )}
        </EditDrawer>
    );
}

/**
 * Design S8: the last working day; from the next day the account sees nothing, its access closes, and the clients the
 * employee manages are to be handed over. The person and the whole history stay.
 */
export function DismissDialog({ employee, onClose, onDone }: { employee: Employee | null; onClose: () => void; onDone?: () => void }) {
    const toast = useToast();
    const { dismiss } = useEmployeeMutations();
    const [last, setLast] = React.useState<string | null>(today());
    const account = useAccount({ subject: employee?.accountSubject ?? undefined });
    const access = useEmployeeAccess(employee?.id);
    const clients = useParties({ managerId: employee?.id, role: "Client" });

    React.useEffect(() => {
        if (!employee) return;
        setLast(today());
        dismiss.reset();
    }, [employee]);

    const grants = (access.data?.assignments ?? []).filter((a) => a.id !== null && open(a)).length;
    const managed = employee ? (clients.data?.total ?? 0) : 0;
    const from = last ? addDays(last, 1) : null;

    return (
        <Modal
            open={employee !== null}
            onClose={onClose}
            size="confirm"
            title="Уволить сотрудника?"
            description={employee ? `${shortName(employee.fullName)} · табельный ${employee.personnelNumber}` : undefined}
            onSubmit={() =>
                employee &&
                from &&
                dismiss.mutate({ id: employee.id, data: { date: from } }, { onSuccess: () => (toast.success(`${shortName(employee.fullName)} уволен(а)`), onClose(), onDone?.()) })
            }
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" variant="destructive" pending={dismiss.isPending} disabled={!last || last > today()}>
                        Уволить
                    </Button>
                </>
            }
        >
            <ErrorBanner error={dismiss.error} />
            <Field label="Последний рабочий день" htmlFor="dismiss-last" error={last && last > today() ? "Не позже сегодняшнего дня" : null}>
                <DateInput id="dismiss-last" className="w-full" value={last} onValueChange={setLast} />
            </Field>
            {from && (
                <div className="flex flex-col gap-2.5 text-[13px] leading-[1.45]">
                    <span>С {formatDate(from)}:</span>
                    <ul className="flex list-disc flex-col gap-1.5 pl-5">
                        <li>
                            {employee?.accountSubject ? (
                                <>
                                    учётная запись <b className="font-semibold">{account.data?.login ?? "…"}</b> потеряет доступ к данным;
                                </>
                            ) : (
                                "учётной записи у сотрудника нет;"
                            )}
                        </li>
                        <li>
                            {grants > 0
                                ? `${plural(grants, "закроется", "закроются", "закроются")} ${grants} ${plural(grants, "назначение", "назначения", "назначений")} доступа;`
                                : "назначений доступа нет;"}
                        </li>
                        <li>
                            {managed > 0 ? `клиентов на сотруднике: ${managed}, передайте их другому менеджеру.` : "клиентов, которых ведёт сотрудник, нет."}
                        </li>
                    </ul>
                    <p className="text-muted-foreground">Лицо и вся история остаются в базе.</p>
                </div>
            )}
        </Modal>
    );
}
