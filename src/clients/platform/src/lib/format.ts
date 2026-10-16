// Design rules «Деньги, даты, числа»: 184 600,00 · ДД.ММ.ГГГГ · 9,5 % · empty is «—».

export const EMPTY = "—";

const number = new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 10 });
const money = new Intl.NumberFormat("ru-RU", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** An ISO date (yyyy-MM-dd) as ДД.ММ.ГГГГ. */
export function formatDate(iso: string | null | undefined): string {
    if (!iso) return EMPTY;
    const [y, m, d] = iso.slice(0, 10).split("-");
    return `${d}.${m}.${y}`;
}

/** A moment as ДД.ММ.ГГГГ ЧЧ:ММ in the user's time zone. */
export function formatMoment(iso: string | null | undefined): string {
    if (!iso) return EMPTY;
    const date = new Date(iso);
    const pad = (n: number) => String(n).padStart(2, "0");
    return `${pad(date.getDate())}.${pad(date.getMonth() + 1)}.${date.getFullYear()} ${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

/** ДД.ММ.ГГГГ to ISO, or null when the text is not a real date. */
export function parseDate(text: string): string | null {
    const match = /^(\d{2})\.(\d{2})\.(\d{4})$/.exec(text.trim());
    if (!match) return null;
    const [, d, m, y] = match;
    const date = new Date(Date.UTC(Number(y), Number(m) - 1, Number(d)));
    return date.getUTCDate() === Number(d) && date.getUTCMonth() === Number(m) - 1 ? `${y}-${m}-${d}` : null;
}

export function formatNumber(value: number | null | undefined): string {
    return value === null || value === undefined ? EMPTY : number.format(value).replace(/ /g, " ");
}

export function formatMoney(value: number | null | undefined): string {
    return value === null || value === undefined ? EMPTY : money.format(value).replace(/ /g, " ");
}

/** Accepts both «12,5» and «12.5»; null for anything else. */
export function parseNumber(text: string): number | null {
    const normalized = text.replace(/\s/g, "").replace(",", ".");
    if (normalized === "" || !/^-?\d+(\.\d+)?$/.test(normalized)) return null;
    return Number(normalized);
}

/** Local today as yyyy-MM-dd. */
export function today(): string {
    const now = new Date();
    const pad = (n: number) => String(n).padStart(2, "0");
    return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
}

/** A size in bytes as ГБ (or МБ under a gigabyte), 1024-based as PostgreSQL counts it. */
export function formatBytes(value: number | null | undefined): string {
    if (value === null || value === undefined) return EMPTY;
    const gb = value / 1024 ** 3;
    if (gb >= 1) return `${formatNumber(gb >= 10 ? Math.round(gb) : Math.round(gb * 10) / 10)} ГБ`;
    const mb = value / 1024 ** 2;
    return `${formatNumber(mb >= 10 ? Math.round(mb) : Math.round(mb * 10) / 10)} МБ`;
}
