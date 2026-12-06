import type { SVGProps } from "react";

/** Stroke icons from the design (lucide geometry), sized by the caller's font. */
function Icon(props: SVGProps<SVGSVGElement>) {
    return (
        <svg
            width="16"
            height="16"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="1.75"
            strokeLinecap="round"
            strokeLinejoin="round"
            aria-hidden="true"
            {...props}
        />
    );
}

export function EyeIcon() {
    return (
        <Icon>
            <path d="M2 12s3-7 10-7 10 7 10 7-3 7-10 7-10-7-10-7Z" />
            <circle cx="12" cy="12" r="3" />
        </Icon>
    );
}

export function EyeOffIcon() {
    return (
        <Icon>
            <path d="M10.7 5.1A10.7 10.7 0 0 1 12 5c7 0 10 7 10 7a13.2 13.2 0 0 1-1.7 2.7" />
            <path d="M6.6 6.6A13.5 13.5 0 0 0 2 12s3 7 10 7a9.7 9.7 0 0 0 5.4-1.6" />
            <path d="M9.9 9.9a3 3 0 1 0 4.2 4.2" />
            <line x1="2" y1="2" x2="22" y2="22" />
        </Icon>
    );
}

export function AlertCircleIcon() {
    return (
        <Icon className="lc-alert-icon">
            <circle cx="12" cy="12" r="10" />
            <line x1="12" y1="8" x2="12" y2="12" />
            <line x1="12" y1="16" x2="12.01" y2="16" />
        </Icon>
    );
}

export function ClockIcon() {
    return (
        <Icon className="lc-alert-icon">
            <circle cx="12" cy="12" r="10" />
            <polyline points="12 6 12 12 16 14" />
        </Icon>
    );
}

export function InfoIcon() {
    return (
        <Icon className="lc-alert-icon">
            <circle cx="12" cy="12" r="10" />
            <line x1="12" y1="16" x2="12" y2="12" />
            <line x1="12" y1="8" x2="12.01" y2="8" />
        </Icon>
    );
}

export function ArrowLeftIcon() {
    return (
        <Icon>
            <path d="m12 19-7-7 7-7" />
            <path d="M19 12H5" />
        </Icon>
    );
}

export function Logo() { return <Icon><path d="M12 22c5-2 8-5.5 8-10V5l-8-3-8 3v7c0 4.5 3 8 8 10Z" /></Icon>; }
