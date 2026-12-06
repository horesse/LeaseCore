import { Skeleton as AntSkeleton } from "antd";

export function Skeleton({ className }: { className?: string }) {
    return <AntSkeleton.Input aria-hidden className={`aegis-skeleton block ${className ?? ""}`} />;
}
