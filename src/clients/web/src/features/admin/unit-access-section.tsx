import * as React from "react";
import { toast } from "sonner";
import type { EmployeeDto as Employee, OrgUnitDto as OrgUnit, UnitAccessGrantDto } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { EMPTY, formatDate, today } from "@/lib/format";
import { depthOf, useEmployeeAccess, useUnitAccessMutations } from "./api";

const stateLabel: Record<UnitAccessGrantDto["state"], string> = { Active: "Действует", Expired: "Истёк", Revoked: "Отозван" };

/**
 * ORG-17, ORG-18 in the employee card: the units whose records the employee sees, as OpenFGA answers now (their own
 * unit, or wider by a grant), and the grants to other units for a while: a stand-in during a vacation, an audit.
 */
export function UnitAccessSection({ employee, units }: { employee: Employee; units: OrgUnit[] }) {
    const access = useEmployeeAccess(employee.id);
    const { grant, revoke } = useUnitAccessMutations();
    const own = units.find((u) => u.id === employee.unitId);
    // A unit within the employee's own is seen anyway.
    const choices = units.filter((u) => !own || (u.path !== own.path && !u.path.startsWith(`${own.path}.`)));
    const [unitId, setUnitId] = React.useState<number | null>(null);
    const [validTo, setValidTo] = React.useState<string | null>(null);
    const [reason, setReason] = React.useState("");
    const dismissed = !!employee.dismissedOn;

    React.useEffect(() => {
        setUnitId(null);
        setValidTo(null);
        setReason("");
        grant.reset();
    }, [employee.id]);

    return (
        <section className="space-y-3">
            <h3 className="pt-2 text-sm font-semibold">Доступ к данным</h3>
            {access.isLoading ? (
                <Skeleton className="h-16" />
            ) : (
                <>
                    <div className="text-[13px]">
                        <span className="text-muted-foreground">Видит записи: </span>
                        {access.data?.sees.length ? (
                            access.data.sees.map((u) => (
                                <Badge key={u.id} variant="outline" className="mr-1.5" title={u.path}>
                                    {u.name} и ниже
                                </Badge>
                            ))
                        ) : (
                            <span>{dismissed ? "ничего: работник уволен" : "ничего"}</span>
                        )}
                    </div>
                    {!!access.data?.grants.length && (
                        <Table>
                            <TableHeader>
                                <TableRow>
                                    <TableHead>Подразделение</TableHead>
                                    <TableHead className="w-28">По</TableHead>
                                    <TableHead>Основание</TableHead>
                                    <TableHead className="w-28">Статус</TableHead>
                                    <TableHead className="w-24" />
                                </TableRow>
                            </TableHeader>
                            <TableBody>
                                {access.data.grants.map((g) => (
                                    <TableRow key={g.id}>
                                        <TableCell>{g.unitName}</TableCell>
                                        <TableCell className="tabular">{formatDate(g.validTo)}</TableCell>
                                        <TableCell title={g.grantedByName ? `Выдал: ${g.grantedByName}` : undefined}>{g.reason}</TableCell>
                                        <TableCell>
                                            <Badge variant={g.state === "Active" ? "success" : "secondary"}>{stateLabel[g.state]}</Badge>
                                        </TableCell>
                                        <TableCell className="text-right">
                                            {g.state === "Active" ? (
                                                <Button
                                                    size="sm"
                                                    variant="ghost"
                                                    pending={revoke.isPending && revoke.variables?.grantId === g.id}
                                                    onClick={() =>
                                                        revoke.mutate({ id: employee.id, grantId: g.id }, { onSuccess: () => toast.success(`Доступ к «${g.unitName}» отозван`) })
                                                    }
                                                >
                                                    Отозвать
                                                </Button>
                                            ) : (
                                                EMPTY
                                            )}
                                        </TableCell>
                                    </TableRow>
                                ))}
                            </TableBody>
                        </Table>
                    )}
                </>
            )}
            {!dismissed && (
                <form
                    className="space-y-3 rounded-md border p-3"
                    onSubmit={(e) => {
                        e.preventDefault();
                        if (unitId && validTo)
                            grant.mutate(
                                { id: employee.id, data: { unitId, validTo, reason } },
                                { onSuccess: (g) => (toast.success(`Доступ к «${g.unitName}» выдан по ${formatDate(g.validTo)}`), setUnitId(null), setReason("")) },
                            );
                    }}
                >
                    <ErrorBanner error={grant.error} />
                    <Field label="Открыть подразделение" htmlFor="grant-unit" hint="Сотрудник увидит записи подразделения и всех нижестоящих, как свои.">
                        <NativeSelect id="grant-unit" value={unitId ?? ""} onChange={(e) => setUnitId(e.target.value ? Number(e.target.value) : null)}>
                            <option value="">Выберите подразделение</option>
                            {choices.map((u) => (
                                <option key={u.id} value={u.id} disabled={!!u.validTo && u.validTo <= today()}>
                                    {"  ".repeat(depthOf(u))}
                                    {u.name}
                                </option>
                            ))}
                        </NativeSelect>
                    </Field>
                    <Field label="Последний день доступа" htmlFor="grant-to" hint="Включительно; доступ закрывается сам в полночь следующего дня.">
                        <DateInput id="grant-to" value={validTo} onValueChange={setValidTo} />
                    </Field>
                    <Field label="Основание" htmlFor="grant-reason">
                        <Input id="grant-reason" value={reason} maxLength={500} placeholder="Замещение на время отпуска" onChange={(e) => setReason(e.target.value)} />
                    </Field>
                    <div className="flex justify-end">
                        <Button type="submit" pending={grant.isPending} disabled={!unitId || !validTo || !reason.trim()}>
                            Выдать доступ
                        </Button>
                    </div>
                </form>
            )}
        </section>
    );
}
