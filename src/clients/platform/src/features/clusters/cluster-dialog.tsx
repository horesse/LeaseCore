import * as React from "react";
import { useNavigate } from "@tanstack/react-router";
import { toast } from "sonner";
import { useClusterConnect, useClusterCreate, useClusterDelete, useClusterUpdate } from "@/api/generated/clusters/clusters";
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
 * server holds one database and takes no new companies; the connection string is entered here (kept sealed) or is a
 * secret of the deployment.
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
    const [connection, setConnection] = React.useState("");
    const [pooler, setPooler] = React.useState("");
    const shared = tier === "Shared";
    const errors = mutation.error?.fieldErrors ?? {};
    const fields = ["id", "name", "tier", "location", "diskGb", "maxDatabases", "acceptsTenants", "note", "connectionString", "pooler"];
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
                { data: { id: id.trim(), ...body, connectionString: connection.trim() || null, pooler: pooler.trim() || null } },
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
                        {cluster
                            ? "Строка подключения меняется отдельным действием на карточке кластера."
                            : "Строку подключения можно ввести здесь или задать в секретах развёртывания."}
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
                    {!cluster && (
                        <Field
                            label="Строка подключения"
                            htmlFor="cluster-connection"
                            hint={
                                <>
                                    Хранится зашифрованной; без неё берётся <span className="font-mono">ConnectionStrings:cluster-{id.trim() || "<код>"}</span> стенда.
                                </>
                            }
                            error={errors.connectionString}
                            className="col-span-2"
                        >
                            <Input
                                id="cluster-connection"
                                type="password"
                                autoComplete="off"
                                className="font-mono"
                                placeholder="Host=…;Port=5432;Username=…;Password=…"
                                value={connection}
                                onChange={(e) => setConnection(e.target.value)}
                                maxLength={1000}
                            />
                        </Field>
                    )}
                    {!cluster && <PoolerField id="cluster-pooler" cluster={id.trim()} value={pooler} onChange={setPooler} error={errors.pooler} className="col-span-2" />}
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

/** The address of the pool of connections (PgBouncer) the companies' traffic goes through; empty: the deployment's. */
function PoolerField({
    id,
    cluster,
    value,
    onChange,
    error,
    className,
}: {
    id: string;
    cluster: string;
    value: string;
    onChange: (value: string) => void;
    error?: string | string[] | null;
    className?: string;
}) {
    return (
        <Field
            label="Пул подключений"
            htmlFor={id}
            hint={
                <>
                    Адрес PgBouncer перед кластером, через него ходят базы компаний. Пустое поле: <span className="font-mono">ConnectionStrings:cluster-{cluster || "<код>"}-pooler</span>{" "}
                    стенда, а без него напрямую к серверу.
                </>
            }
            error={error}
            className={className}
        >
            <Input id={id} className="font-mono" placeholder="pooler.example:5432" value={value} onChange={(e) => onChange(e.target.value)} maxLength={260} />
        </Field>
    );
}

/** C2 «Подключение и пул»: a new connection string of the cluster and its pool's address in the registry, or back to the deployment's (empty). */
export function ConnectionDialog({ cluster, open, onOpenChange }: { cluster: ClusterRowDto; open: boolean; onOpenChange: (open: boolean) => void }) {
    const refresh = useRefresh();
    const connect = useClusterConnect({ mutation: { onSuccess: refresh } });
    const [connection, setConnection] = React.useState("");
    const [pooler, setPooler] = React.useState(cluster.poolerRegistered ? (cluster.pooler ?? "") : "");
    const error = connect.error?.fieldErrors.connectionString;
    const poolerError = connect.error?.fieldErrors.pooler;

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent className="w-[560px]">
                <DialogHeader>
                    <DialogTitle>Подключение {cluster.id}</DialogTitle>
                    <DialogDescription>
                        Сейчас: {cluster.connection ? <span className="font-mono">{cluster.connection}</span> : "из конфигурации"}. Компании на кластере переподключатся к
                        новому адресу.
                    </DialogDescription>
                </DialogHeader>
                <form
                    id="connection-form"
                    className="flex flex-col gap-4"
                    onSubmit={(e) => {
                        e.preventDefault();
                        connect.mutate(
                            { id: cluster.id, data: { connectionString: connection.trim() || null, pooler: pooler.trim() || null } },
                            {
                                onSuccess: () => {
                                    toast.success(connection.trim() ? `Кластер ${cluster.id}: строка подключения сохранена` : `Кластер ${cluster.id}: подключение из конфигурации`);
                                    onOpenChange(false);
                                },
                            },
                        );
                    }}
                >
                    <Field
                        label="Строка подключения"
                        htmlFor="connection-string"
                        hint={
                            <>
                                Хранится зашифрованной. Пустое поле вернёт <span className="font-mono">ConnectionStrings:cluster-{cluster.id}</span> стенда.
                            </>
                        }
                        error={error}
                    >
                        <Input
                            id="connection-string"
                            type="password"
                            autoComplete="off"
                            className="font-mono"
                            placeholder="Host=…;Port=5432;Username=…;Password=…"
                            value={connection}
                            onChange={(e) => setConnection(e.target.value)}
                            maxLength={1000}
                            autoFocus
                        />
                    </Field>
                    <PoolerField id="connection-pooler" cluster={cluster.id} value={pooler} onChange={setPooler} error={poolerError} />
                </form>
                <ErrorBanner error={connect.error && !error && !poolerError ? connect.error : null} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="connection-form" pending={connect.isPending}>
                        {connection.trim() ? "Сохранить" : pooler.trim() ? "Сохранить, подключение из конфигурации" : "Брать из конфигурации"}
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** C2 «Удалить кластер»: only an empty cluster leaves the registry; the platform says why not otherwise. */
export function DeleteClusterDialog({ cluster, open, onOpenChange }: { cluster: ClusterRowDto; open: boolean; onOpenChange: (open: boolean) => void }) {
    const refresh = useRefresh();
    const navigate = useNavigate();
    // The card is gone with the cluster: leave it first, so the refresh does not ask for it again.
    const remove = useClusterDelete({
        mutation: {
            onSuccess: async () => {
                toast.success(`Кластер ${cluster.id} удалён из реестра`);
                await navigate({ to: "/clusters" });
                return refresh();
            },
        },
    });

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Удалить кластер {cluster.id}?</DialogTitle>
                    <DialogDescription>
                        Кластер уйдёт из реестра платформы, сам сервер PostgreSQL и его данные не трогаются. Удалить можно только кластер без баз компаний, идущих переносов и восстановлений.
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={remove.error} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button variant="destructive" pending={remove.isPending} onClick={() => remove.mutate({ id: cluster.id })}>
                        Удалить кластер
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
