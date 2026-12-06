import type { ReactNode } from "react";
import { Empty } from "antd";
import { Inbox } from "lucide-react";

export function EmptyState({ title, children }: { title: string; children?: ReactNode }) {
    return (
        <Empty
            className="m-0 border bg-card px-6 py-8"
            image={<Inbox size={28} className="mx-auto text-zinc-400" aria-hidden />}
            styles={{ image: { height: 28 } }}
            description={title}
        >
            {children}
        </Empty>
    );
}
