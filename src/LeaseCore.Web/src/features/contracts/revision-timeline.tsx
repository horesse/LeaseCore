import type { RevisionSummaryDto as RevisionSummary } from "@/api/generated/model";
import { formatDate } from "@/lib/format";
import { cn } from "@/lib/utils";

/** The local calendar day of a moment, yyyy-MM-dd. */
function dayOf(moment: string): string {
    const d = new Date(moment);
    const pad = (n: number) => String(n).padStart(2, "0");
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/**
 * The revision in force on <paramref name="on"/> as it was known at the end of <paramref name="known"/>: of the
 * revisions recorded by then, the one with the latest effective date not after <paramref name="on"/>, the later
 * recorded one on a tie. The same rule as the server's «договор на дату, как мы знали».
 */
export function revisionAt(revisions: RevisionSummary[], on: string, known: string): RevisionSummary | null {
    let best: RevisionSummary | null = null;
    for (const r of revisions) {
        if (dayOf(r.signedAt) > known || r.effectiveFrom > on) continue;
        if (!best || r.effectiveFrom > best.effectiveFrom || (r.effectiveFrom === best.effectiveFrom && r.signedAt > best.signedAt)) best = r;
    }
    return best;
}

const palette = ["bg-zinc-200 text-zinc-800", "bg-sky-200 text-sky-900", "bg-emerald-200 text-emerald-900", "bg-amber-200 text-amber-900", "bg-violet-200 text-violet-900", "bg-rose-200 text-rose-900"];

/**
 * CTR-9: the revisions on both time axes. Across: the business date the terms apply to («действует с»); down: the
 * day we learned them («записана»), newest on top. Each cell is the revision in force there, so a retroactive
 * agreement shows as a block that reaches left, under the dates it rewrote. A click opens the contract at that point.
 */
export function RevisionTimeline({
    revisions,
    end,
    onPick,
}: {
    revisions: RevisionSummary[];
    /** The last day of the schedule, the right edge. */
    end: string;
    onPick: (on: string, known: string) => void;
}) {
    const columns = [...new Set(revisions.map((r) => r.effectiveFrom))].sort();
    const rows = [...new Set(revisions.map((r) => dayOf(r.signedAt)))].sort().reverse();
    const color = (r: RevisionSummary) => palette[(r.number - 1) % palette.length];

    return (
        <section aria-label="Таймлайн редакций" className="flex flex-col gap-2 rounded-xl border p-5">
            <h2 className="text-[15px] font-semibold">Таймлайн редакций</h2>
            <p className="text-[13px] text-muted-foreground">
                По горизонтали дата, с которой действуют условия, по вертикали день, когда редакцию записали. Нажмите на клетку, чтобы открыть договор на эту дату, как его знали тогда.
            </p>
            <div className="overflow-x-auto">
                <table className="w-full border-separate border-spacing-1 text-[13px]" data-testid="revision-timeline">
                    <thead>
                        <tr>
                            <th className="w-32 text-left text-xs font-normal text-muted-foreground">Записана \ действует</th>
                            {columns.map((c, i) => (
                                <th key={c} className="text-left text-xs font-normal text-muted-foreground tabular">
                                    {formatDate(c)} – {formatDate(i + 1 < columns.length ? columns[i + 1] : end)}
                                </th>
                            ))}
                        </tr>
                    </thead>
                    <tbody>
                        {rows.map((known) => (
                            <tr key={known}>
                                <th className="text-left text-xs font-normal text-muted-foreground tabular">{formatDate(known)}</th>
                                {columns.map((on) => {
                                    const r = revisionAt(revisions, on, known);
                                    return (
                                        <td key={on} className="p-0">
                                            {r ? (
                                                <button
                                                    type="button"
                                                    data-testid={`timeline-${on}-${known}`}
                                                    title={`${r.kindName}, подписана ${formatDate(r.signedOn)}, действует с ${formatDate(r.effectiveFrom)}`}
                                                    className={cn("h-9 w-full rounded-md px-2 text-left font-medium hover:ring-2 hover:ring-zinc-400", color(r))}
                                                    onClick={() => onPick(on, known)}
                                                >
                                                    Редакция {r.number}
                                                </button>
                                            ) : (
                                                <div className="h-9 rounded-md border border-dashed text-center leading-9 text-xs text-muted-foreground">не знали</div>
                                            )}
                                        </td>
                                    );
                                })}
                            </tr>
                        ))}
                    </tbody>
                </table>
            </div>
        </section>
    );
}
