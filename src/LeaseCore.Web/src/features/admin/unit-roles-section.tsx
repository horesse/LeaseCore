import * as React from "react";
import { toast } from "sonner";
import type {
    EmployeeDto as Employee,
    OrgUnitDto as OrgUnit,
    UnitRoleKind,
} from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";
import {
    Table,
    TableBody,
    TableCell,
    TableHead,
    TableHeader,
    TableRow,
} from "@/components/ui/table";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { EMPTY, formatDate, today } from "@/lib/format";
import { depthOf, useEmployeeAccess, useUnitAccessMutations } from "./api";

export const unitRoleLabels: Record<UnitRoleKind, string> = {
    DealManager: "Менеджер по сделкам",
    ComplianceOfficer: "Комплаенс-офицер",
    Accountant: "Бухгалтер",
    Head: "Руководитель подразделения",
};

const unitRoles = Object.keys(unitRoleLabels) as UnitRoleKind[];

/**
 * ORG-19 in the employee card: roles held in a unit and everything below it instead of the whole company (an
 * accountant of one branch). The employee sees the unit's records and changes them under the role; the same role from
 * Keycloak still holds in the whole company.
 */
export function UnitRolesSection({
    employee,
    units,
}: {
    employee: Employee;
    units: OrgUnit[];
}) {
    const access = useEmployeeAccess(employee.id);
    const { assignRole, revokeRole } = useUnitAccessMutations();
    const [unitId, setUnitId] = React.useState<number | null>(null);
    const [role, setRole] = React.useState<UnitRoleKind>("DealManager");
    const dismissed = !!employee.dismissedOn;
    const held = access.data?.roles.filter((r) => !r.revokedAt) ?? [];

    React.useEffect(() => {
        setUnitId(null);
        assignRole.reset();
    }, [employee.id]);

    return (
        <section className="space-y-3">
            <h3 className="pt-2 text-sm font-semibold">
                Роли в подразделениях
            </h3>
            <p className="text-[13px] text-muted-foreground">
                Роль действует в подразделении и всех нижестоящих: сотрудник
                видит их записи и меняет их по этой роли. Роль из учётной записи
                действует во всей компании. Руководитель подразделения одобряет
                запросы доступа к нему.
            </p>
            {held.length > 0 && (
                <Table>
                    <TableHeader>
                        <TableRow>
                            <TableHead>Роль</TableHead>
                            <TableHead>Подразделение</TableHead>
                            <TableHead className="w-28">С</TableHead>
                            <TableHead className="w-24" />
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {held.map((r) => (
                            <TableRow key={r.id}>
                                <TableCell>
                                    <Badge variant="outline">
                                        {unitRoleLabels[r.role]}
                                    </Badge>
                                </TableCell>
                                <TableCell title={r.unitPath}>
                                    {r.unitName} и ниже
                                </TableCell>
                                <TableCell
                                    className="tabular"
                                    title={
                                        r.assignedByName
                                            ? `Назначил: ${r.assignedByName}`
                                            : undefined
                                    }
                                >
                                    {formatDate(r.assignedAt)}
                                </TableCell>
                                <TableCell className="text-right">
                                    {dismissed ? (
                                        EMPTY
                                    ) : (
                                        <Button
                                            size="sm"
                                            variant="ghost"
                                            pending={
                                                revokeRole.isPending &&
                                                revokeRole.variables?.roleId ===
                                                    r.id
                                            }
                                            onClick={() =>
                                                revokeRole.mutate(
                                                    {
                                                        id: employee.id,
                                                        roleId: r.id,
                                                    },
                                                    {
                                                        onSuccess: () =>
                                                            toast.success(
                                                                `Роль «${unitRoleLabels[r.role]}» в «${r.unitName}» снята`,
                                                            ),
                                                    },
                                                )
                                            }
                                        >
                                            Снять
                                        </Button>
                                    )}
                                </TableCell>
                            </TableRow>
                        ))}
                    </TableBody>
                </Table>
            )}
            {!dismissed && (
                <form
                    className="space-y-3 rounded-md border p-3"
                    onSubmit={(e) => {
                        e.preventDefault();
                        if (unitId)
                            assignRole.mutate(
                                { id: employee.id, data: { unitId, role } },
                                {
                                    onSuccess: (r) => (
                                        toast.success(
                                            `Роль «${unitRoleLabels[r.role]}» в «${r.unitName}» назначена`,
                                        ),
                                        setUnitId(null)
                                    ),
                                },
                            );
                    }}
                >
                    <ErrorBanner error={assignRole.error} />
                    <div className="grid grid-cols-2 gap-3">
                        <Field label="Роль" htmlFor="unit-role">
                            <NativeSelect
                                id="unit-role"
                                value={role}
                                onChange={(e) =>
                                    setRole(e.target.value as UnitRoleKind)
                                }
                            >
                                {unitRoles.map((r) => (
                                    <option key={r} value={r}>
                                        {unitRoleLabels[r]}
                                    </option>
                                ))}
                            </NativeSelect>
                        </Field>
                        <Field label="В подразделении" htmlFor="unit-role-unit">
                            <NativeSelect
                                id="unit-role-unit"
                                value={unitId ?? ""}
                                onChange={(e) =>
                                    setUnitId(
                                        e.target.value
                                            ? Number(e.target.value)
                                            : null,
                                    )
                                }
                            >
                                <option value="">Выберите подразделение</option>
                                {units.map((u) => (
                                    <option
                                        key={u.id}
                                        value={u.id}
                                        disabled={
                                            !!u.validTo && u.validTo <= today()
                                        }
                                    >
                                        {"  ".repeat(depthOf(u))}
                                        {u.name}
                                    </option>
                                ))}
                            </NativeSelect>
                        </Field>
                    </div>
                    <div className="flex justify-end">
                        <Button
                            type="submit"
                            pending={assignRole.isPending}
                            disabled={!unitId}
                        >
                            Назначить роль
                        </Button>
                    </div>
                </form>
            )}
        </section>
    );
}
