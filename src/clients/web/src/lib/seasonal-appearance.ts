import { useEffect, useState } from "react";

export type WinterChoice = "auto" | "on" | "off";

const preferenceKey = "leasecore.winter";
const calendar = new Intl.DateTimeFormat("en-US", { timeZone: "Europe/Minsk", month: "numeric", day: "numeric" });

export function isWinterPeriod(date: Date): boolean {
    const parts = calendar.formatToParts(date);
    const month = Number(parts.find((part) => part.type === "month")?.value);
    const day = Number(parts.find((part) => part.type === "day")?.value);
    return (month === 12 && day >= 25) || (month === 1 && day <= 7);
}

function preference(): WinterChoice {
    try {
        const value = localStorage.getItem(preferenceKey);
        return value === "on" || value === "off" ? value : "auto";
    } catch {
        return "auto";
    }
}

export function useSeasonalAppearance() {
    const [choice, setChoice] = useState(preference);
    const [inPeriod, setInPeriod] = useState(() => isWinterPeriod(new Date()));

    useEffect(() => {
        const updateDate = () => setInPeriod(isWinterPeriod(new Date()));
        const updatePreference = (event: StorageEvent) => {
            if (event.key === preferenceKey || event.key === null) setChoice(preference());
        };
        const timer = window.setInterval(updateDate, 60_000);
        document.addEventListener("visibilitychange", updateDate);
        window.addEventListener("storage", updatePreference);
        return () => {
            window.clearInterval(timer);
            document.removeEventListener("visibilitychange", updateDate);
            window.removeEventListener("storage", updatePreference);
        };
    }, []);

    return {
        choice,
        active: choice === "on" || (choice === "auto" && inPeriod),
        setChoice: (next: WinterChoice) => {
            setChoice(next);
            try {
                localStorage.setItem(preferenceKey, next);
            } catch {
                // With blocked storage, keep the current tab's choice.
            }
        },
    };
}
