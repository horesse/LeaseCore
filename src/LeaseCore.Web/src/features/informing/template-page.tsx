import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Check, Trash2, X } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Textarea } from "@/components/ui/textarea";
import { Breadcrumbs } from "@/components/common/page";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { cn } from "@/lib/utils";
import { useLetterGetSettings } from "@/api/generated/informing/informing";
import type { InformingEvent, TemplateRequest } from "@/api/generated/model";
import { useCatalog, useTemplate, useTemplateMutations } from "./api";
import { useCanManageInforming } from "./subscriptions-page";

const tagPattern = /\{\{\s*([A-Za-z][A-Za-z0-9_.]*)\s*\}\}/g;

function tagsOf(text: string): string[] {
    return [...new Set([...text.matchAll(tagPattern)].map((m) => m[1]))];
}

/** One letter template: name, subject, text with tags; the tags of an event to click in; the letter as a client sees it. */
export function TemplatePage({ templateId }: { templateId?: number }) {
    const stored = useTemplate(templateId);
    if (stored.error) {
        return (
            <div className="p-6">
                <ErrorBanner error={stored.error} />
            </div>
        );
    }
    if (templateId !== undefined && !stored.data) {
        return (
            <div className="p-6">
                <Skeleton className="h-96" />
            </div>
        );
    }
    const initial: TemplateRequest = stored.data
        ? { name: stored.data.name, subject: stored.data.subject, body: stored.data.body }
        : {
              name: "",
              subject: "Договор {{contract.number}}: платёж {{payment.dueDate}}",
              body: "Здравствуйте, {{client.contactName}}!\n\nНапоминаем: по договору {{contract.number}} от {{contract.date}} платёж № {{payment.number}} в размере {{payment.amount}} {{contract.currency}} нужно внести до {{payment.dueDate}}.\n\nК оплате с учётом аванса на счёте: {{payment.toPay}} {{contract.currency}}.\n\nС уважением, {{manager.name}}",
          };
    return (
        <TemplateEditor
            key={stored.data?.updatedAt ?? "new"}
            id={templateId}
            initial={initial}
            usedBy={stored.data?.usedBy ?? []}
            usedEvent={stored.data?.usedBy[0]?.event}
        />
    );
}

function TemplateEditor({ id, initial, usedBy, usedEvent }: { id?: number; initial: TemplateRequest; usedBy: { id: number; name: string }[]; usedEvent?: InformingEvent }) {
    const navigate = useNavigate();
    const canManage = useCanManageInforming();
    const catalog = useCatalog();
    const settings = useLetterGetSettings();
    const { create, update, remove } = useTemplateMutations();
    const [value, setValue] = React.useState(initial);
    const [event, setEvent] = React.useState<InformingEvent>(usedEvent ?? "PaymentDue");
    const [deleting, setDeleting] = React.useState(false);
    const body = React.useRef<HTMLTextAreaElement>(null);
    const save = id === undefined ? create : update;
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const definition = catalog.data?.events.find((e) => e.event === event);
    const known = new Set(definition?.fields.map((f) => f.name) ?? []);
    const used = tagsOf(`${value.subject}\n${value.body}`);
    const sample = (name: string) => `[${definition?.fields.find((f) => f.name === name)?.label ?? name}]`;
    const render = (text: string) => text.replace(tagPattern, (_, tag: string) => sample(tag));
    const groups = [...new Set(definition?.fields.map((f) => f.group) ?? [])];

    const insert = (tag: string) => {
        const area = body.current;
        const text = `{{${tag}}}`;
        if (!area) return setValue({ ...value, body: value.body + text });
        const start = area.selectionStart;
        const next = value.body.slice(0, start) + text + value.body.slice(area.selectionEnd);
        setValue({ ...value, body: next });
        requestAnimationFrame(() => {
            area.focus();
            area.setSelectionRange(start + text.length, start + text.length);
        });
    };

    const submit = () => {
        if (id === undefined) {
            create.mutate({ data: value }, {
                onSuccess: (t) => (toast.success(`Шаблон «${t.name}» создан`), void navigate({ to: "/informing/templates/$templateId", params: { templateId: String(t.id) } })),
            });
        } else {
            update.mutate({ id, data: value }, { onSuccess: (t) => toast.success(`Шаблон «${t.name}» сохранён`) });
        }
    };

    return (
        <div className="flex min-h-full flex-col">
            <Breadcrumbs
                items={[
                    { label: "Администрирование" },
                    { label: "Информирование", to: "/informing" },
                    { label: "Шаблоны писем", to: "/informing/templates" },
                    { label: id === undefined ? "Новый шаблон" : initial.name },
                ]}
            />
            <div className="flex items-center justify-between gap-4 px-6 pt-5 pb-4">
                <h1 className="text-[22px] font-semibold tracking-tight">{id === undefined ? "Новый шаблон письма" : "Шаблон письма"}</h1>
                {canManage && (
                    <div className="flex items-center gap-2">
                        {id !== undefined && (
                            <Button variant="ghost" className="text-destructive" disabled={usedBy.length > 0} onClick={() => setDeleting(true)}>
                                <Trash2 aria-hidden /> Удалить
                            </Button>
                        )}
                        <Button variant="outline" asChild>
                            <Link to="/informing/templates">Отмена</Link>
                        </Button>
                        <Button pending={save.isPending} onClick={submit}>
                            Сохранить
                        </Button>
                    </div>
                )}
            </div>
            <div className="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)] gap-6 px-6 pb-8">
                <div className="flex flex-col gap-4">
                    <ErrorBanner error={save.error} />
                    <Field label="Название шаблона" htmlFor="name" error={errors.name}>
                        <Input id="name" value={value.name} disabled={!canManage} onChange={(e) => setValue({ ...value, name: e.target.value })} placeholder="Напоминание об оплате" />
                    </Field>
                    <Field label="Тема" htmlFor="subject" error={errors.subject}>
                        <Input id="subject" value={value.subject} disabled={!canManage} onChange={(e) => setValue({ ...value, subject: e.target.value })} />
                    </Field>
                    <Field label="Текст письма" htmlFor="body" error={errors.body} hint="Пустая строка начинает новый абзац. Тег пишется в двойных фигурных скобках: {{contract.number}}.">
                        <Textarea
                            id="body"
                            ref={body}
                            className="min-h-72 font-mono text-[13px] leading-relaxed"
                            value={value.body}
                            disabled={!canManage}
                            onChange={(e) => setValue({ ...value, body: e.target.value })}
                        />
                    </Field>
                    <section className="flex flex-col gap-2 rounded-[10px] border p-4" aria-label="Проверка тегов">
                        <h2 className="text-sm font-semibold">
                            Проверка тегов · {used.filter((t) => known.has(t)).length} из {used.length} есть у события «{definition?.name}»
                        </h2>
                        <div className="flex flex-wrap gap-1.5">
                            {used.map((t) => (
                                <span
                                    key={t}
                                    className={cn(
                                        "inline-flex items-center gap-1 rounded-md border px-1.5 py-0.5 font-mono text-xs",
                                        known.has(t) ? "border-green-200 bg-green-50 text-green-800" : "border-red-200 bg-red-50 text-red-800",
                                    )}
                                >
                                    {known.has(t) ? <Check className="size-3" aria-hidden /> : <X className="size-3" aria-hidden />}
                                    {t}
                                </span>
                            ))}
                            {used.length === 0 && <span className="text-[13px] text-muted-foreground">В тексте нет тегов.</span>}
                        </div>
                        {usedBy.length > 0 && (
                            <p className="text-xs text-muted-foreground">
                                Шаблоном пользуются: {usedBy.map((s) => `«${s.name}»`).join(", ")}. Тег, которого нет у их события, сохранить нельзя.
                            </p>
                        )}
                    </section>
                </div>
                <div className="flex flex-col gap-4">
                    <div className="flex flex-col gap-3 rounded-[10px] border p-4" aria-label="Теги события">
                        <div className="flex items-center justify-between gap-2">
                            <h2 className="text-sm font-semibold">Теги события</h2>
                            <NativeSelect aria-label="Событие" dense className="w-64" value={event} onChange={(e) => setEvent(e.target.value as InformingEvent)}>
                                {(catalog.data?.events ?? []).map((e) => (
                                    <option key={e.event} value={e.event}>
                                        {e.name}
                                    </option>
                                ))}
                            </NativeSelect>
                        </div>
                        {groups.map((g) => (
                            <div key={g} className="flex flex-col gap-1">
                                <span className="text-xs text-muted-foreground">{g}</span>
                                <div className="flex flex-wrap gap-1.5">
                                    {definition!.fields
                                        .filter((f) => f.group === g)
                                        .map((f) => (
                                            <button
                                                key={f.name}
                                                type="button"
                                                title={f.label}
                                                disabled={!canManage}
                                                onClick={() => insert(f.name)}
                                                className="rounded-md border px-1.5 py-0.5 font-mono text-xs hover:bg-accent disabled:cursor-default"
                                            >
                                                {f.name}
                                            </button>
                                        ))}
                                </div>
                            </div>
                        ))}
                        <p className="text-xs text-muted-foreground">Нажмите на тег, чтобы вставить его в текст. Деньги приходят как «1 234,50», даты как «05.11.2026».</p>
                    </div>
                    <div className="flex flex-col gap-2 rounded-[10px] border bg-zinc-50 p-4" aria-label="Как выглядит письмо">
                        <h2 className="text-sm font-semibold">Как выглядит письмо</h2>
                        <div className="text-xs text-muted-foreground">
                            От: {settings.data ? `${settings.data.senderName} <${settings.data.senderAddress}>` : "…"} · Кому: клиент договора
                        </div>
                        <div className="font-medium">{render(value.subject)}</div>
                        <div className="flex flex-col gap-3 text-[13px] leading-relaxed">
                            {render(value.body)
                                .split(/\n\s*\n/)
                                .map((p, i) => (
                                    <p key={i} className="whitespace-pre-wrap">
                                        {p}
                                    </p>
                                ))}
                        </div>
                        <p className="text-xs text-muted-foreground">В квадратных скобках подставятся данные договора. Проверить на настоящем договоре можно в подписке.</p>
                    </div>
                </div>
            </div>
            <Dialog open={deleting} onOpenChange={setDeleting}>
                <DialogContent>
                    <DialogHeader>
                        <DialogTitle>Удалить шаблон «{initial.name}»?</DialogTitle>
                        <DialogDescription>Шаблоном не пользуется ни одна подписка. Отправленные письма в журнале останутся как были.</DialogDescription>
                    </DialogHeader>
                    <ErrorBanner error={remove.error} />
                    <DialogFooter>
                        <Button variant="outline" onClick={() => setDeleting(false)}>
                            Отмена
                        </Button>
                        <Button
                            variant="destructive"
                            pending={remove.isPending}
                            onClick={() => remove.mutate({ id: id! }, { onSuccess: () => (toast.success("Шаблон удалён"), void navigate({ to: "/informing/templates" })) })}
                        >
                            Удалить
                        </Button>
                    </DialogFooter>
                </DialogContent>
            </Dialog>
        </div>
    );
}
