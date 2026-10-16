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

/** Europe/Minsk is UTC+3 all year (no daylight saving since 2011): the business time of the platform's moments. */
const MINSK_OFFSET_MS = 3 * 60 * 60 * 1000;

const pad2 = (n: number) => String(n).padStart(2, "0");

/** A moment's date (ДД.ММ.ГГГГ) and time (ЧЧ:ММ) in Minsk, whatever the browser's zone. */
export function minskParts(moment: Date | string): { date: string; time: string; month: string; day: string } {
    const shifted = new Date(new Date(moment).getTime() + MINSK_OFFSET_MS);
    const day = pad2(shifted.getUTCDate());
    const month = pad2(shifted.getUTCMonth() + 1);
    return {
        date: `${day}.${month}.${shifted.getUTCFullYear()}`,
        time: `${pad2(shifted.getUTCHours())}:${pad2(shifted.getUTCMinutes())}`,
        month,
        day,
    };
}

/** A moment as ДД.ММ.ГГГГ ЧЧ:ММ in Minsk. */
export function formatMinsk(iso: string | null | undefined): string {
    if (!iso) return EMPTY;
    const { date, time } = minskParts(iso);
    return `${date} ${time}`;
}

/** A date (ДД.ММ.ГГГГ) and a time (ЧЧ:ММ or ЧЧ:ММ:СС) in Minsk as an ISO instant with its offset, or null when they are not real. */
export function minskInstant(dateText: string, timeText: string): string | null {
    const date = parseDate(dateText);
    const match = /^(\d{1,2}):(\d{2})(?::(\d{2}))?$/.exec(timeText.trim());
    if (!date || !match) return null;
    const [, h, m, s = "00"] = match;
    if (Number(h) > 23 || Number(m) > 59 || Number(s) > 59) return null;
    return `${date}T${pad2(Number(h))}:${m}:${s}+03:00`;
}

/** A span of time as «12 с», «41 мин», «8 ч 25 мин» or «3 дн. 4 ч». */
export function formatDuration(ms: number | null | undefined): string {
    if (ms === null || ms === undefined || ms < 0) return EMPTY;
    const seconds = Math.round(ms / 1000);
    if (seconds < 60) return `${seconds} с`;
    const minutes = Math.floor(seconds / 60);
    if (minutes < 60) return `${minutes} мин`;
    const hours = Math.floor(minutes / 60);
    if (hours < 24) return minutes % 60 ? `${hours} ч ${minutes % 60} мин` : `${hours} ч`;
    const days = Math.floor(hours / 24);
    return hours % 24 ? `${days} дн. ${hours % 24} ч` : `${days} дн.`;
}
