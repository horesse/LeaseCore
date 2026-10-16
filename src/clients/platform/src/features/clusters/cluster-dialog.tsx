import * as React from "react";
import { toast } from "sonner";
import { useClusterCreate, useClusterUpdate } from "@/api/generated/clusters/clusters";
import type { ClusterRowDto, ClusterTier } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NativeSelect } from "@/components/ui/native-select";
import { Textarea } from "@/components/ui/textarea";
import { clusterTierNames } from "@/lib/labels";

const tiers: ClusterTier[] = ["Shared", "Dedicated", "TenantServer"];

/** What a change of the registry refreshes: the clusters, the companies' cards (their cluster's name) and the journal. */
function useRefresh() {
    const invalidate = useInvalidate();
    return () => invalidate("/api/clusters", "/api/tenants", "/api/journal");
}

const whole = (text: string) => (/^\d+$/.test(text.trim()) ? Number(text.trim()) : null);

/**
 * C1 «Новый кластер» and C2 «Изменить»: the registry's record of a cluster. A dedicated cluster or a company's own
 * server holds one database and takes no new companies; the connection string is a secret of the deployment.
 */
export function ClusterDialog({ cluster, open, onOpenChange }: { cluster?: ClusterRowDto; open: boolean; onOpenChange: (open: boolean) => void }) {
    const refresh = useRefresh();
    const create = useClusterCreate({ mutation: { onSuccess: refresh } });
    const update = useClusterUpdate({ mutation: { onSuccess: refresh } });
    const mutation = cluster ? update : create;
    const [id, setId] = React.useState("");
    const [name, setName] = React.useState(cluster?.name ?? "");
    const [tier, setTier] = React.useState<ClusterTier>(cluster?.tier ?? "Shared");
    const [location, setLocation] = React.useState(cluster?.location ?? "");
    const [disk, setDisk] = React.useState(cluster?.diskGb != null ? String(cluster.diskGb) : "");
    const [max, setMax] = React.useState(String(cluster?.maxDatabases ?? 30));
    const [accepts, setAccepts] = React.useState(cluster?.acceptsTenants ?? true);
    const [note, setNote] = React.useState(cluster?.note ?? "");
    const shared = tier === "Shared";
    const errors = mutation.error?.fieldErrors ?? {};
    const fields = ["id", "name", "tier", "location", "diskGb", "maxDatabases", "acceptsTenants", "note"];
    const general = mutation.error && !fields.some((f) => errors[f]) ? mutation.error : null;

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        const body = {
            name: name.trim(),
            tier,
            location: location.trim() || null,
            diskGb: whole(disk),
            maxDatabases: shared ? (whole(max) ?? 0) : 1,
            acceptsTenants: shared && accepts,
            note: note.trim() || null,
        };
        if (cluster) {
            update.mutate(
                { id: cluster.id, data: body },
                {
                    onSuccess: () => {
                        toast.success(`Кластер ${cluster.id} сохранён`);
                        onOpenChange(false);
                    },
                },
            );
        } else {
            create.mutate(
                { data: { id: id.trim(), ...body } },
                {
                    onSuccess: () => {
                        toast.success(`Кластер ${id.trim()} добавлен`);
                        onOpenChange(false);
                    },
                },
            );
        }
    };

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent className="w-[600px]">
                <DialogHeader>
                    <DialogTitle>{cluster ? `Изменить кластер ${cluster.id}` : "Новый кластер"}</DialogTitle>
                    <DialogDescription>
                        Строка подключения <span className="font-mono">cluster-{cluster?.id ?? (id.trim() || "<код>")}</span> задаётся в секретах развёртывания, а не здесь.
                    </DialogDescription>
                </DialogHeader>
                <form id="cluster-form" className="grid grid-cols-2 gap-4" onSubmit={submit}>
                    {!cluster && (
                        <Field label="Код" htmlFor="cluster-id" hint="Латиница, цифры и дефис, например pg-shared-03." error={errors.id}>
                            <Input id="cluster-id" className="font-mono" value={id} onChange={(e) => setId(e.target.value)} required maxLength={40} autoFocus />
                        </Field>
                    )}
                    <Field label="Название" htmlFor="cluster-name" error={errors.name} className={cluster ? "col-span-2" : undefined}>
                        <Input id="cluster-name" value={name} onChange={(e) => setName(e.target.value)} required maxLength={100} />
                    </Field>
                    <Field label="Уровень" htmlFor="cluster-tier" error={errors.tier}>
                        <NativeSelect id="cluster-tier" value={tier} onChange={(e) => setTier(e.target.value as ClusterTier)}>
                            {tiers.map((t) => (
                                <option key={t} value={t}>
                                    {clusterTierNames[t]}
                                </option>
                            ))}
                        </NativeSelect>
                    </Field>
                    <Field label="Расположение" htmlFor="cluster-location" hint="ЦОД или адрес сервера." error={errors.location}>
                        <Input id="cluster-location" value={location} onChange={(e) => setLocation(e.target.value)} maxLength={100} />
                    </Field>
                    <Field label="Диск, ГБ" htmlFor="cluster-disk" hint="Необязательно." error={errors.diskGb}>
                        <Input id="cluster-disk" inputMode="numeric" value={disk} onChange={(e) => setDisk(e.target.value)} />
                    </Field>
                    <Field
                        label="Баз не больше"
                        htmlFor="cluster-max"
                        hint={shared ? undefined : "На выделенном кластере и сервере арендатора одна база."}
                        error={errors.maxDatabases}
                    >
                        <Input id="cluster-max" inputMode="numeric" value={shared ? max : "1"} disabled={!shared} onChange={(e) => setMax(e.target.value)} required />
                    </Field>
                    <div className="col-span-2 flex items-start gap-2.5">
                        <Checkbox id="cluster-accepts" checked={shared && accepts} disabled={!shared} onCheckedChange={(v) => setAccepts(v === true)} />
                        <div className="flex flex-col gap-1">
                            <Label htmlFor="cluster-accepts">Принимает новые компании</Label>
                            <p className="text-xs text-muted-foreground">
                                {shared ? "Новая компания идёт на наименее заполненный такой кластер." : "Сюда компании только переносят."}
                            </p>
                        </div>
                    </div>
                    <Field label="Заметка" htmlFor="cluster-note" error={errors.note} className="col-span-2">
                        <Textarea id="cluster-note" rows={2} value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} />
                    </Field>
                    <div className="col-span-2">
                        <ErrorBanner error={general} />
                    </div>
                </form>
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="cluster-form" pending={mutation.isPending}>
                        {cluster ? "Сохранить" : "Добавить кластер"}
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
