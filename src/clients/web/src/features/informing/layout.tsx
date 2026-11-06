/** «1,2 МБ», «61 КБ». */
export function formatSize(bytes: number): string {
    if (bytes >= 1024 * 1024) return `${(bytes / 1024 / 1024).toLocaleString("ru-RU", { maximumFractionDigits: 1 })} МБ`;
    return `${Math.max(1, Math.round(bytes / 1024))} КБ`;
}
