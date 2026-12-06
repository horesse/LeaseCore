import { useUnsavedForm } from "@/lib/use-unsaved-form";
import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Braces, ChevronLeft, Paperclip } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Popover } from "antd";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Badge, Segmented } from "@/components/common/detail-ui";
import { useContracts } from "@/features/contracts/api";
import { cn } from "@/lib/utils";
import { useLetterGetSettings } from "@/api/generated/informing/informing";
import type { EventDto, InformingEvent, TemplatePreviewDto, TemplateRequest } from "@/api/generated/model";
import { plural, useCatalog, useTemplate, useTemplateMutations, useTemplatePreview } from "./api";
import { useCanManageInforming } from "./subscriptions-page";

const tagPattern = /\{\{\s*([A-Za-z][A-Za-z0-9_.]*)\s*\}\}/g;

function tagsOf(text: string): string[] {
    return [...new Set([...text.matchAll(tagPattern)].map((m) => m[1]))];
}

type Field = EventDto["fields"][number];
type View = "text" | "split" | "preview";

/** Design I4: one letter template on the whole screen, the text on the left and the letter as a client sees it on the right. */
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
            savedAt={stored.data?.updatedAt}
            usedBy={stored.data?.usedBy ?? []}
            usedEvent={stored.data?.usedBy[0]?.event}
        />
    );
}

/** Where the caret of a textarea is, in pixels from its top left corner: a hidden copy of the text up to the caret. */
function caretOf(area: HTMLTextAreaElement): { top: number; left: number } {
    const style = getComputedStyle(area);
    const mirror = document.createElement("div");
    for (const p of ["fontFamily", "fontSize", "fontWeight", "lineHeight", "letterSpacing", "padding", "border", "boxSizing", "whiteSpace", "wordWrap"] as const) {
        mirror.style[p] = style[p];
    }
    mirror.style.position = "absolute";
    mirror.style.visibility = "hidden";
    mirror.style.whiteSpace = "pre-wrap";
    mirror.style.width = `${area.clientWidth}px`;
    mirror.textContent = area.value.slice(0, area.selectionStart);
    const mark = document.createElement("span");
    mark.textContent = "​";
    mirror.appendChild(mark);
    document.body.appendChild(mirror);
    const top = mark.offsetTop + parseFloat(style.lineHeight || "20") - area.scrollTop;
    const left = mark.offsetLeft;
    mirror.remove();
    return { top, left };
}

/** The «{» the caret stands after, with what is typed after it: «{Дог» or «{{contract.n». */
function openBrace(text: string, caret: number): { start: number; query: string } | null {
    const before = text.slice(0, caret);
    const at = before.lastIndexOf("{");
    if (at < 0) return null;
    const typed = before.slice(at + 1);
    if (/[\s}]/.test(typed) || typed.length > 40) return null;
    const start = at > 0 && before[at - 1] === "{" ? at - 1 : at;
    return { start, query: typed.toLowerCase() };
}

function TemplateEditor({
    id,
    initial,
    savedAt,
    usedBy,
    usedEvent,
}: {
    id?: number;
    initial: TemplateRequest;
    savedAt?: string;
    usedBy: { id: number; name: string }[];
    usedEvent?: InformingEvent;
}) {
    const toast = useToast();
    const navigate = useNavigate();
    const canManage = useCanManageInforming();
    const catalog = useCatalog();
    const { create, update, sendToSelf } = useTemplateMutations();
    const [value, setValue] = React.useState(initial);
    const [baseline, setBaseline] = React.useState(initial);
    useUnsavedForm(canManage && JSON.stringify(value) !== JSON.stringify(baseline));
    const [event, setEvent] = React.useState<InformingEvent>(usedEvent ?? "PaymentDue");
    const [view, setView] = React.useState<View>("split");
    const [contract, setContract] = React.useState("");
    const [complete, setComplete] = React.useState<{ start: number; query: string; top: number; left: number; index: number } | null>(null);
    const body = React.useRef<HTMLTextAreaElement>(null);
    const save = id === undefined ? create : update;
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const definition = catalog.data?.events.find((e) => e.event === event);
    const fields = definition?.fields ?? [];
    const known = new Set(fields.map((f) => f.name));
    const used = tagsOf(`${value.subject}\n${value.body}`);
    const unknown = used.filter((t) => !known.has(t));
    const contracts = useContracts({});
    const options = contracts.data?.items ?? [];
    const number = contract || options[0]?.number || "";
    const matches = complete
        ? fields.filter((f) => !complete.query || f.name.toLowerCase().includes(complete.query) || f.label.toLowerCase().includes(complete.query)).slice(0, 8)
        : [];

    const put = (tag: string, from?: number) => {
        const area = body.current;
        const text = `{{${tag}}}`;
        if (!area) return setValue({ ...value, body: value.body + text });
        const start = from ?? area.selectionStart;
        const next = value.body.slice(0, start) + text + value.body.slice(area.selectionEnd);
        setValue({ ...value, body: next });
        setComplete(null);
        requestAnimationFrame(() => {
            area.focus();
            area.setSelectionRange(start + text.length, start + text.length);
        });
    };

    const typed = (area: HTMLTextAreaElement) => {
        const brace = openBrace(area.value, area.selectionStart);
        if (!brace) return setComplete(null);
        const caret = caretOf(area);
        setComplete((c) => ({ ...brace, ...caret, index: c && c.query === brace.query ? c.index : 0 }));
    };

    const keys = (e: React.KeyboardEvent<HTMLTextAreaElement>) => {
        if (!complete || matches.length === 0) return;
        if (e.key === "ArrowDown" || e.key === "ArrowUp") {
            e.preventDefault();
            const step = e.key === "ArrowDown" ? 1 : -1;
            setComplete({ ...complete, index: (complete.index + step + matches.length) % matches.length });
        } else if (e.key === "Enter" || e.key === "Tab") {
            e.preventDefault();
            put(matches[Math.min(complete.index, matches.length - 1)].name, complete.start);
        } else if (e.key === "Escape") {
            e.preventDefault();
            setComplete(null);
        }
    };

    const submit = () => {
        if (id === undefined) {
            create.mutate(
                { data: value },
                {
                    onSuccess: (t) => (
                        toast.success(`Шаблон «${t.name}» создан`), void navigate({ to: "/informing/templates/$templateId", params: { templateId: String(t.id) }, ignoreBlocker: true })
                    ),
                },
            );
        } else {
            update.mutate({ id, data: value }, { onSuccess: (t) => { setBaseline(value); toast.success(`Шаблон «${t.name}» сохранён`); } });
        }
    };

    const toSelf = () =>
        sendToSelf.mutate(
            { data: { subject: value.subject, body: value.body, event, contract: number } },
            { onSuccess: () => toast.success("Письмо ушло на вашу почту"), onError: (e) => toast.error(e.message) },
        );

    return (
        <div className="flex h-screen flex-col bg-background">
            <header className="flex h-14 shrink-0 items-center gap-3 border-b px-6">
                <Link to="/informing/templates" className="flex items-center gap-1 text-[13px] whitespace-nowrap text-zinc-600 hover:text-foreground">
                    <ChevronLeft className="size-4" aria-hidden /> Шаблоны писем
                </Link>
                <span className="h-5 w-px bg-border" aria-hidden />
                <Input
                    id="name"
                    aria-label="Название шаблона"
                    aria-invalid={!!errors.name}
                    placeholder="Название шаблона"
                    value={value.name}
                    disabled={!canManage}
                    onChange={(e) => setValue({ ...value, name: e.target.value })}
                    className="h-9 max-w-80 border-transparent px-1.5 text-base font-semibold shadow-none hover:border-input focus-visible:border-input"
                />
                {usedBy.length > 0 && (
                    <Badge>
                        в {usedBy.length} {plural(usedBy.length, "подписке", "подписках", "подписках")}
                    </Badge>
                )}
                <div className="ml-auto flex items-center gap-2">
                    {savedAt && (
                        <span className="text-[13px] whitespace-nowrap text-muted-foreground">
                            Сохранено в {new Date(savedAt).toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit" })}
                        </span>
                    )}
                    <Segmented<View>
                        label="Вид"
                        current={view}
                        onSelect={setView}
                        items={[
                            { key: "text", label: "Только текст" },
                            { key: "split", label: "Рядом" },
                            { key: "preview", label: "Только превью" },
                        ]}
                    />
                    <Button variant="outline" disabled={!number} pending={sendToSelf.isPending} onClick={toSelf}>
                        Отправить себе
                    </Button>
                    {canManage && (
                        <Button pending={save.isPending} onClick={submit}>
                            Сохранить
                        </Button>
                    )}
                </div>
            </header>
            <div className={cn("grid min-h-0 flex-1", view === "split" ? "grid-cols-[minmax(0,1.35fr)_minmax(0,1fr)]" : "grid-cols-1")}>
                {view !== "preview" && (
                    <div className="flex min-h-0 flex-col">
                        {save.error && (
                            <div className="px-6 pt-3">
                                <ErrorBanner error={save.error} />
                            </div>
                        )}
                        <div className="flex items-center gap-4 border-b px-6 py-3">
                            <label htmlFor="subject" className="w-12 shrink-0 text-[13px] text-muted-foreground">
                                Тема
                            </label>
                            <Input
                                id="subject"
                                aria-invalid={!!errors.subject}
                                value={value.subject}
                                disabled={!canManage}
                                onChange={(e) => setValue({ ...value, subject: e.target.value })}
                                className="h-9 border-transparent px-1.5 text-[15px] shadow-none hover:border-input focus-visible:border-input"
                            />
                        </div>
                        <div className="flex flex-wrap items-center gap-3 border-b bg-zinc-50 px-6 py-2">
                            <FieldPicker fields={fields} disabled={!canManage} onPick={(name) => put(name)} />
                            <SelectField aria-label="Событие" dense className="w-64" value={event} onChange={(selection) => setEvent(selection as InformingEvent)}>
                                {(catalog.data?.events ?? []).map((e) => (
                                    <option key={e.event} value={e.event}>
                                        {e.name}
                                    </option>
                                ))}
                            </SelectField>
                            <span className="text-xs text-muted-foreground">Наберите «{"{"}», чтобы вставить поле. Пустая строка начинает абзац.</span>
                        </div>
                        <div className="relative min-h-0 flex-1">
                            <textarea
                                id="body"
                                ref={body}
                                aria-label="Текст письма"
                                aria-invalid={!!errors.body}
                                spellCheck
                                className="size-full resize-none bg-transparent px-12 py-8 text-[15px] leading-[1.75] outline-none disabled:cursor-default"
                                value={value.body}
                                disabled={!canManage}
                                onChange={(e) => (setValue({ ...value, body: e.target.value }), typed(e.target))}
                                onKeyDown={keys}
                                onClick={(e) => typed(e.currentTarget)}
                                onBlur={() => setTimeout(() => setComplete(null), 150)}
                            />
                            {complete && matches.length > 0 && (
                                <div
                                    role="listbox"
                                    aria-label="Поля события"
                                    className="absolute z-20 w-80 border bg-popover p-1.5"
                                    style={{ top: complete.top + 6, left: Math.min(complete.left, (body.current?.clientWidth ?? 400) - 330) }}
                                >
                                    {matches.map((f, i) => (
                                        <button
                                            key={f.name}
                                            type="button"
                                            role="option"
                                            aria-selected={i === complete.index}
                                            onMouseDown={(e) => (e.preventDefault(), put(f.name, complete.start))}
                                            className={cn(
                                                "flex w-full items-center justify-between gap-3 px-2.5 py-1.5 text-left",
                                                i === complete.index && "bg-amber-50",
                                            )}
                                        >
                                            <span className="font-mono text-xs">{f.name}</span>
                                            <span className="truncate text-xs text-muted-foreground">{f.label}</span>
                                        </button>
                                    ))}
                                    <div className="mt-1 border-t px-2.5 pt-1.5 text-[11px] text-muted-foreground">↑↓ выбрать · Enter вставить · Esc закрыть</div>
                                </div>
                            )}
                        </div>
                        <section aria-label="Проверка тегов" className="flex flex-wrap items-center gap-2 border-t px-6 py-3 text-[13px]">
                            <span className="text-muted-foreground">
                                Теги: {used.length - unknown.length} из {used.length} есть у события «{definition?.name}»
                            </span>
                            {unknown.map((t) => (
                                <span key={t} className="border border-red-200 bg-red-50 px-1.5 py-0.5 font-mono text-xs text-red-800">
                                    {t}
                                </span>
                            ))}
                            {usedBy.length > 0 && (
                                <span className="text-xs text-muted-foreground">
                                    · шаблоном пользуются {usedBy.map((s) => `«${s.name}»`).join(", ")}; тег, которого нет у их события, сохранить нельзя
                                </span>
                            )}
                        </section>
                    </div>
                )}
                {view !== "text" && (
                    <Preview
                        subject={value.subject}
                        body={value.body}
                        event={event}
                        number={number}
                        contracts={options.map((c) => ({ number: c.number, client: c.clientName }))}
                        onContract={setContract}
                        sample={(text) => text.replace(tagPattern, (_, tag: string) => `[${fields.find((f) => f.name === tag)?.label ?? tag}]`)}
                        split={view === "split"}
                    />
                )}
            </div>
        </div>
    );
}

/** Design I4, «{ } Поле»: the fields of the event by group, a click puts the tag at the caret. */
function FieldPicker({ fields, disabled, onPick }: { fields: Field[]; disabled: boolean; onPick: (name: string) => void }) {
    const [open, setOpen] = React.useState(false);
    const groups = [...new Set(fields.map((f) => f.group))];
    return (
        <Popover trigger="click" placement="bottomLeft" open={open} onOpenChange={setOpen} content={
            <div className="max-h-96 w-96 overflow-y-auto">
                {groups.map((g) => (
                    <div key={g} className="flex flex-col py-1">
                        <span className="px-2 pb-1 text-xs text-muted-foreground">{g}</span>
                        {fields
                            .filter((f) => f.group === g)
                            .map((f) => (
                                <button
                                    key={f.name}
                                    type="button"
                                    onClick={() => (onPick(f.name), setOpen(false))}
                                    className="flex items-center justify-between gap-3 px-2 py-1 text-left hover:bg-accent"
                                >
                                    <span className="font-mono text-xs">{f.name}</span>
                                    <span className="truncate text-xs text-muted-foreground">{f.label}</span>
                                </button>
                            ))}
                    </div>
                ))}
                </div>
        }>
                <Button variant="ghost" size="sm" disabled={disabled} className="text-amber-800">
                    <Braces aria-hidden /> Поле
                </Button>
        </Popover>
    );
}

function useDebounced<T>(value: T, ms: number): T {
    const [debounced, setDebounced] = React.useState(value);
    React.useEffect(() => {
        const timer = setTimeout(() => setDebounced(value), ms);
        return () => clearTimeout(timer);
    }, [value, ms]);
    return debounced;
}

/** Design I4 «Как увидит клиент»: the letter with the data of a real contract, as mail or on a phone. */
function Preview({
    subject,
    body,
    event,
    number,
    contracts,
    onContract,
    sample,
    split,
}: {
    subject: string;
    body: string;
    event: InformingEvent;
    number: string;
    contracts: { number: string; client: string }[];
    onContract: (number: string) => void;
    sample: (text: string) => string;
    split: boolean;
}) {
    const settings = useLetterGetSettings();
    const preview = useTemplatePreview();
    const [device, setDevice] = React.useState<"mail" | "phone">("mail");
    const request = useDebounced(JSON.stringify({ subject, body, event, contract: number }), 400);
    const { mutate } = preview;
    React.useEffect(() => {
        const r = JSON.parse(request) as { subject: string; body: string; event: InformingEvent; contract: string };
        if (r.contract) mutate({ ...r });
    }, [request, mutate]);
    const data: TemplatePreviewDto | undefined = number ? preview.data : undefined;
    const real = !!data && data.body !== null && data.subject !== null;
    const shownSubject = real ? data.subject : sample(subject);
    const shownBody = real ? data.body! : sample(body);

    return (
        <section aria-label="Как увидит клиент" className={cn("flex min-h-0 flex-col gap-4 overflow-y-auto bg-zinc-100 px-6 py-5", split && "border-l")}>
            <div className="flex flex-wrap items-center gap-2">
                <h2 className="mr-auto text-sm font-semibold">Как увидит клиент</h2>
                <SelectField aria-label="Договор для превью" dense className="w-72" value={number} onChange={(selection) => onContract(selection)}>
                    {contracts.length === 0 && <option value="">Договоров пока нет</option>}
                    {contracts.map((c) => (
                        <option key={c.number} value={c.number}>
                            {c.number} · {c.client}
                        </option>
                    ))}
                </SelectField>
                <Segmented
                    label="Где читают"
                    current={device}
                    onSelect={setDevice}
                    items={[
                        { key: "mail", label: "Почта" },
                        { key: "phone", label: "Телефон" },
                    ]}
                />
            </div>
            <article
                aria-label="Письмо"
                className={cn("flex flex-col overflow-hidden  border bg-card", device === "phone" && "mx-auto w-[375px] max-w-full", !split && device === "mail" && "mx-auto w-full max-w-[720px]")}
            >
                <div className="flex flex-col gap-0.5 border-b px-4 py-3 text-xs text-muted-foreground">
                    <span>От: {data?.sender ?? (settings.data ? `${settings.data.senderName} <${settings.data.senderAddress}>` : "…")}</span>
                    <span>Кому: {data?.recipient ?? data?.clientName ?? "клиент договора"}</span>
                    <span className="pt-1 text-sm font-semibold text-foreground">{shownSubject}</span>
                </div>
                <div className="flex flex-col gap-3 px-5 py-4 text-[13px] leading-relaxed">
                    {shownBody.split(/\n\s*\n/).map((p, i) => (
                        <p key={i} className="whitespace-pre-wrap">
                            {p}
                        </p>
                    ))}
                </div>
                {real && (
                    <div className="flex items-center gap-1.5 border-t px-4 py-2.5 text-xs text-muted-foreground">
                        <Paperclip className="size-3.5" aria-hidden /> Вложения задаёт подписка
                    </div>
                )}
            </article>
            <p className="text-xs text-muted-foreground">
                {!number
                    ? "В квадратных скобках подставятся данные договора."
                    : data?.problem
                      ? data.problem
                      : real
                        ? data.empty.length === 0 && data.unknown.length === 0
                            ? "Подставлены данные реального договора. Пустых полей нет."
                            : [
                                  data.empty.length > 0 && `Пусто у договора: ${data.empty.join(", ")}.`,
                                  data.unknown.length > 0 && `Нет у события: ${data.unknown.join(", ")}.`,
                              ]
                                  .filter(Boolean)
                                  .join(" ")
                        : "Подставляем данные договора…"}
            </p>
        </section>
    );
}
