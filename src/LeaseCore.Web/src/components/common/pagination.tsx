import { ChevronLeft, ChevronRight } from "lucide-react";
import { Button } from "@/components/ui/button";

export const PAGE_SIZE = 50;

export function paginate<T>(rows: T[], page: number, size = PAGE_SIZE): T[] {
    return rows.slice((page - 1) * size, page * size);
}

/** Pagination everywhere, no virtual or infinite scroll; the page number lives in the URL. */
export function Pagination({
    total,
    page,
    size = PAGE_SIZE,
    onPage,
    note,
}: {
    total: number;
    page: number;
    size?: number;
    onPage: (page: number) => void;
    note?: string;
}) {
    const pages = Math.max(1, Math.ceil(total / size));
    const from = total === 0 ? 0 : (page - 1) * size + 1;
    const to = Math.min(total, page * size);
    return (
        <div className="flex items-center justify-between text-[13px] text-muted-foreground">
            <span>
                Показано {from}–{to} из {total}
            </span>
            <div className="flex items-center gap-3">
                {note && <span>{note}</span>}
                {pages > 1 && (
                    <div className="flex items-center gap-1">
                        <Button variant="outline" size="icon" aria-label="Предыдущая страница" disabled={page <= 1} onClick={() => onPage(page - 1)}>
                            <ChevronLeft />
                        </Button>
                        <span className="tabular px-2">
                            {page} / {pages}
                        </span>
                        <Button variant="outline" size="icon" aria-label="Следующая страница" disabled={page >= pages} onClick={() => onPage(page + 1)}>
                            <ChevronRight />
                        </Button>
                    </div>
                )}
            </div>
        </div>
    );
}
