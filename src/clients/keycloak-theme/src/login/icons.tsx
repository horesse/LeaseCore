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
            strokeWidth="2"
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

export function SpinnerIcon() {
    return (
        <Icon className="lc-spinner">
            <path d="M21 12a9 9 0 1 1-6.2-8.6" />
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

export function Logo() {
    return (
        <svg width="32" height="32" viewBox="0 0 32 32" fill="none" aria-hidden="true">
            <rect x="0.5" y="0.5" width="31" height="31" rx="7.5" stroke="#52525b" />
            <path d="M10 9v14h12" stroke="#fafafa" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
            <path d="M15 18l3-3 2 2 3-4" stroke="var(--lc-accent)" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
    );
}

/** Amortization bars: the first four (paid) are in the accent colour. */
export function ScheduleChart() {
    const heights = [160, 136, 124, 112, 102, 92, 82, 74, 64, 56, 48, 40];
    return (
        <svg width="524" height="220" viewBox="0 0 524 220" fill="none" aria-hidden="true">
            <g stroke="#3f3f46" strokeWidth="1">
                <line x1="0" y1="219.5" x2="524" y2="219.5" />
                <line x1="0" y1="164.5" x2="524" y2="164.5" strokeDasharray="3 5" />
                <line x1="0" y1="109.5" x2="524" y2="109.5" strokeDasharray="3 5" />
                <line x1="0" y1="54.5" x2="524" y2="54.5" strokeDasharray="3 5" />
            </g>
            {heights.map((h, i) => (
                <rect key={i} x={4 + i * 44} y={220 - h} width="28" height={h} rx="3" fill={i < 4 ? "var(--lc-accent)" : "#3f3f46"} />
            ))}
        </svg>
    );
}
