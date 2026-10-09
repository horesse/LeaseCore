import type { Availability } from "@/api/generated/model";
import { formatMoney } from "@/lib/format";

/** What a plan offers of a function, as the comparison and the matrix show it: ✓, «докупка · 190,00» or «—». */
export function Offer({ availability, price }: { availability: Availability; price?: number | null }) {
    if (availability === "Included") return <span className="font-medium text-green-700" aria-label="входит">✓</span>;
    if (availability === "AddOn")
        return (
            <span className="text-[13px] text-muted-foreground">
                докупка{price != null && <span className="font-mono text-xs"> · {formatMoney(price)}</span>}
            </span>
        );
    return (
        <span className="text-muted-foreground" aria-label="недоступна">
            —
        </span>
    );
}
