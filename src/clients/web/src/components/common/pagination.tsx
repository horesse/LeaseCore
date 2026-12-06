import { Pagination as AntPagination, Select } from "antd";
import { ChevronDown, ChevronLeft, ChevronRight } from "lucide-react";

export const PAGE_SIZE = 50;
export const REGISTER_PAGE_SIZE = 25;
const pageSizes = [25, 50, 100];

export function registerPageSize(value: unknown): number | undefined {
    const size = Number(value);
    return pageSizes.includes(size) ? size : undefined;
}

export function paginate<T>(rows: T[], page: number, size = PAGE_SIZE): T[] {
    return rows.slice((page - 1) * size, page * size);
}

export function Pagination({ total, page, size = PAGE_SIZE, onPage, onSize, note }: {
    total: number;
    page: number;
    size?: number;
    onPage: (page: number) => void;
    onSize?: (size: number) => void;
    note?: string;
}) {
    const current = Math.min(page, Math.max(1, Math.ceil(total / size)));
    const from = total === 0 ? 0 : (current - 1) * size + 1;
    const to = Math.min(total, current * size);
    return (
        <div className="flex flex-wrap items-center justify-between gap-2 text-[13px] text-muted-foreground">
            <span><span className="mono">{from}–{to}</span> из <span className="mono">{total}</span></span>
            <div className="flex items-center gap-3">
                {note && <span>{note}</span>}
                {total > 0 && (
                    <AntPagination
                        total={total}
                        current={current}
                        pageSize={size}
                        onChange={onPage}
                        showSizeChanger={false}
                        itemRender={(_, type, element) => type === "prev" || type === "next"
                            ? <button type="button" disabled={type === "prev" ? current <= 1 : to >= total}
                                aria-label={type === "prev" ? "Предыдущая страница" : "Следующая страница"}
                                className="grid size-8 place-items-center border bg-card disabled:text-zinc-400">
                                {type === "prev" ? <ChevronLeft size={16} /> : <ChevronRight size={16} />}
                            </button>
                            : element}
                    />
                )}
                {onSize && (
                    <Select aria-label="Строк на странице" size="small" value={size} onChange={onSize}
                        suffixIcon={<ChevronDown size={14} />} options={pageSizes.map((value) => ({ value, label: <>Строк <span className="mono">{value}</span></> }))} />
                )}
            </div>
        </div>
    );
}
