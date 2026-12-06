import type { FormEvent, ReactNode } from "react";
import { PageBody, PageHeader } from "./page-header";
import type { Crumb } from "./page";

export function FormActions({ children }: { children: ReactNode }) {
    return <div className="aegis-form-actions sticky bottom-0 z-10 flex min-h-14 shrink-0 items-center justify-end gap-2 border-t bg-card px-6 py-2.5">{children}</div>;
}

export function FormPage({ title, crumbs, description, footer, onSubmit, children }: {
    title: ReactNode;
    crumbs: Crumb[];
    description?: ReactNode;
    footer: ReactNode;
    onSubmit?: (event: FormEvent<HTMLFormElement>) => void;
    children: ReactNode;
}) {
    const content = <PageBody className="min-h-full !pb-0">
        <PageHeader crumbs={crumbs} title={title}>{description}</PageHeader>
        <div className="flex flex-1 flex-col gap-4">{children}</div>
        <FormActions>{footer}</FormActions>
    </PageBody>;

    return onSubmit ? <form className="contents" onSubmit={onSubmit}>{content}</form> : content;
}
