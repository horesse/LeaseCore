import * as React from "react";

/** «Как в системе» follows the OS setting and changes with it. */
export type ThemeChoice = "light" | "dark" | "system";

/** Must match the key read by the inline script in index.html, which applies the theme before the first paint. */
const storageKey = "leasecore.theme";
const media = "(prefers-color-scheme: dark)";
const listeners = new Set<() => void>();

function read(): ThemeChoice {
    try {
        const value = localStorage.getItem(storageKey);
        return value === "light" || value === "dark" ? value : "system";
    } catch {
        return "system";
    }
}

function apply(choice: ThemeChoice) {
    const dark = choice === "dark" || (choice === "system" && window.matchMedia(media).matches);
    document.documentElement.classList.toggle("dark", dark);
}

/** Saved per browser for now; moves to the employee's profile when the profile settings appear. */
export function setTheme(choice: ThemeChoice) {
    try {
        if (choice === "system") localStorage.removeItem(storageKey);
        else localStorage.setItem(storageKey, choice);
    } catch {
        // Private mode or blocked storage: the choice lasts until the page is reloaded.
    }
    apply(choice);
    listeners.forEach((l) => l());
}

function subscribe(listener: () => void) {
    listeners.add(listener);
    const query = window.matchMedia(media);
    const onSystem = () => {
        if (read() === "system") apply("system");
        listener();
    };
    query.addEventListener("change", onSystem);
    return () => {
        listeners.delete(listener);
        query.removeEventListener("change", onSystem);
    };
}

/** The current choice; re-renders when it changes here or the OS switches while «Как в системе» is chosen. */
export function useTheme(): [ThemeChoice, (choice: ThemeChoice) => void] {
    const choice = React.useSyncExternalStore(subscribe, read, () => "system" as ThemeChoice);
    return [choice, setTheme];
}
