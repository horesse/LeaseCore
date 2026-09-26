import * as React from "react";

/** The value after it stopped changing for «delay» ms. Compared by content, so a fresh object per render is fine. */
export function useDebounced<T>(value: T, delay = 300): T {
    const key = JSON.stringify(value);
    const [debounced, setDebounced] = React.useState(value);
    const latest = React.useRef(value);
    latest.current = value;
    React.useEffect(() => {
        const timer = setTimeout(() => setDebounced(latest.current), delay);
        return () => clearTimeout(timer);
    }, [key, delay]);
    return debounced;
}
