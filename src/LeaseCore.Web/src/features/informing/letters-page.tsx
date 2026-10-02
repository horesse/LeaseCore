import { useNavigate, useSearch } from "@tanstack/react-router";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Pagination } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { cn } from "@/lib/utils";
import { useSubscriptionList } from "@/api/generated/informing/informing";
import type { LetterStatus } from "@/api/generated/model";
import { statusLabels, useLetters, type LettersSearch } from "./api";
import { InformingHeader } from "./layout";
import { LettersTable } from "./letters-table";

const statuses: LetterStatus[] = ["Sent", "Queued", "Skipped", "Failed"];

/** Informing → Журнал отправок: every letter, what went to the client and why one did not. */
export function LettersPage() {
    const search = useSearch({ from: "/informing/letters" }) as LettersSearch;
    const navigate = useNavigate();
    const letters = useLetters(search);
    const subscriptions = useSubscriptionList();
    const setSearch = (patch: Partial<LettersSearch>) => void navigate({ to: ".", search: ((s: LettersSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });
    const counts = letters.data?.counts ?? {};
    const all = statuses.reduce((a, s) => a + (counts[s] ?? 0), 0);
    const chips: { key?: LetterStatus; awaitingEmail?: true; label: string; count: number }[] = [
        { label: "Все", count: all },
        ...statuses.map((s) => ({ key: s, label: statusLabels[s], count: counts[s] ?? 0 })),
        { awaitingEmail: true, label: "Ждут email", count: counts.AwaitingEmail ?? 0 },
    ];

    return (
        <>
            <InformingHeader crumbs={[{ label: "Журнал отправок" }]} title="Журнал отправок" note="Каждое письмо можно открыть и увидеть как у клиента; не ушло, значит видно почему" />
            <div className="flex flex-col gap-3 px-6 pt-5 pb-6">
                <div className="flex flex-wrap items-center gap-2">
                    {chips.map((chip) => {
                        const active = search.status === chip.key && !!search.awaitingEmail === !!chip.awaitingEmail;
                        return (
                            <button
                                key={chip.label}
                                type="button"
                                aria-pressed={active}
                                onClick={() => setSearch({ status: chip.key, awaitingEmail: chip.awaitingEmail })}
                                className={cn("h-[30px] rounded-full border px-3 text-[13px]", active ? "border-zinc-900 bg-zinc-900 text-zinc-50" : "bg-background hover:bg-accent")}
                            >
                                {chip.label} <span className={active ? "text-zinc-400" : "text-muted-foreground"}>{chip.count}</span>
                            </button>
                        );
                    })}
                    <NativeSelect
                        aria-label="Подписка"
                        dense
                        className="ml-2 w-64"
                        value={search.subscription ?? ""}
                        onChange={(e) => setSearch({ subscription: Number(e.target.value) || undefined })}
                    >
                        <option value="">Все подписки</option>
                        {(subscriptions.data ?? []).map((s) => (
                            <option key={s.id} value={s.id}>
                                {s.name}
                            </option>
                        ))}
                    </NativeSelect>
                    <SearchInput
                        aria-label="Поиск по договору, клиенту, теме"
                        placeholder="Договор, клиент, тема"
                        className="w-64"
                        defaultValue={search.q ?? ""}
                        onKeyDown={(e) => e.key === "Enter" && setSearch({ q: (e.target as HTMLInputElement).value.trim() || undefined })}
                    />
                    {(search.status || search.awaitingEmail || search.subscription || search.q) && (
                        <Button
                            variant="ghost"
                            size="sm"
                            className="text-muted-foreground"
                            onClick={() => setSearch({ status: undefined, awaitingEmail: undefined, subscription: undefined, q: undefined })}
                        >
                            Сбросить
                        </Button>
                    )}
                </div>
                <ErrorBanner error={letters.error} />
                {letters.isLoading ? (
                    <Skeleton className="h-40" />
                ) : letters.data && letters.data.items.length > 0 ? (
                    <LettersTable letters={letters.data.items} />
                ) : (
                    <EmptyState title="Писем нет">Письма появятся, когда наступят события подписок.</EmptyState>
                )}
                <Pagination total={letters.data?.total ?? 0} page={search.page ?? 1} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
                <p className="text-[13px] text-muted-foreground">
                    Адреса замаскированы без права «pii.read». Письмо собирается один раз, когда уходит, и при повторной попытке не меняется. В логи приложения адреса и
                    тексты не попадают.
                </p>
            </div>
        </>
    );
}
