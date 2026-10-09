import { useNavigate, useSearch } from "@tanstack/react-router";
import { X } from "lucide-react";
import { useJournalList } from "@/api/generated/journal/journal";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageTitle } from "@/components/common/page";
import { Skeleton } from "@/components/ui/skeleton";
import { actorName } from "@/lib/labels";
import { JournalTable } from "./journal-table";

/** O4: the journal of the platform, filtered by a company or an administrator from a link. */
export function JournalPage() {
    const search = useSearch({ from: "/journal" });
    const navigate = useNavigate({ from: "/journal" });
    const journal = useJournalList({ tenant: search.tenant, actor: search.actor, take: 500 });
    const chips = [
        search.tenant && { label: `Арендатор: ${search.tenant}`, clear: { tenant: undefined } },
        search.actor && { label: `Кто: ${actorName(search.actor)}`, clear: { actor: undefined } },
    ].filter(Boolean) as { label: string; clear: Record<string, undefined> }[];

    return (
        <div className="flex flex-col pb-8">
            <PageTitle title="Журнал платформы" />
            <div className="flex flex-col gap-4 px-6">
                {chips.length > 0 && (
                    <div className="flex gap-2">
                        {chips.map((c) => (
                            <button
                                key={c.label}
                                type="button"
                                onClick={() => void navigate({ search: (s) => ({ ...s, ...c.clear }) })}
                                className="flex h-8 items-center gap-1.5 rounded-full border bg-card px-3 text-[13px] hover:bg-accent"
                            >
                                {c.label}
                                <X className="size-3.5" aria-label="Убрать фильтр" />
                            </button>
                        ))}
                    </div>
                )}
                <ErrorBanner error={journal.error} />
                {journal.isLoading ? <Skeleton className="h-64 rounded-lg" /> : <JournalTable entries={journal.data ?? []} />}
                <p className="text-xs text-muted-foreground">Журнал только дополняется. Показаны последние 500 записей.</p>
            </div>
        </div>
    );
}
