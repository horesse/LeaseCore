import { Drawer, Modal as AntModal } from "antd";
import { X } from "lucide-react";
import type { FormEvent, ReactNode } from "react";

const widths = { confirm: 440, short: 560, card: 720, wide: 880 };

interface OverlayProps {
    open: boolean;
    onClose?: () => void;
    onOpenChange?: (open: boolean) => void;
    title: ReactNode;
    description?: ReactNode;
    size?: keyof typeof widths;
    footer: ReactNode;
    children?: ReactNode;
    onSubmit?: () => void;
    formSubmit?: (event: FormEvent<HTMLFormElement>) => void;
}

function formHandler(onSubmit?: OverlayProps["onSubmit"], formSubmit?: OverlayProps["formSubmit"]) {
    if (formSubmit) return formSubmit;
    return onSubmit ? (event: FormEvent<HTMLFormElement>) => {
        event.preventDefault();
        onSubmit();
    } : undefined;
}

export function Modal({ open, onClose, onOpenChange, title, description, size = "short", footer, children, onSubmit, formSubmit }: OverlayProps) {
    const submit = formHandler(onSubmit, formSubmit);
    const body = (
        <>
            {description && <p className="mb-4 text-[13px] text-muted-foreground">{description}</p>}
            <div className="flex flex-col gap-4">{children}</div>
            {footer && <div className="-mx-5.5 -mb-5 mt-4 flex justify-end gap-2 border-t bg-zinc-50 px-5.5 py-3">{footer}</div>}
        </>
    );

    return (
        <AntModal open={open} onCancel={() => { onClose?.(); onOpenChange?.(false); }} title={title} width={widths[size]} centered footer={null} destroyOnHidden
            closeIcon={<X size={16} aria-label="Закрыть" />}>
            {submit ? <form onSubmit={submit}>{body}</form> : body}
        </AntModal>
    );
}

export function EditDrawer({ open, onClose, onOpenChange, title, description, width, size, footer, children, onSubmit, formSubmit }: OverlayProps & { width?: number }) {
    const submit = formHandler(onSubmit, formSubmit);
    const body = (
        <>
            <div className="flex min-h-0 flex-1 flex-col gap-4 overflow-auto p-4">
                {description && <p className="text-[13px] text-muted-foreground">{description}</p>}
                {children}
            </div>
            {footer && <div className="flex shrink-0 justify-end gap-2 border-t bg-zinc-50 px-4 py-3">{footer}</div>}
        </>
    );

    return (
        <Drawer open={open} onClose={() => { onClose?.(); onOpenChange?.(false); }} title={title}
            width={width ?? (size ? widths[size] : 520)} destroyOnHidden styles={{ body: { padding: 0, overflow: "hidden" } }}
            closeIcon={<X size={16} aria-label="Закрыть панель" />}>
            {submit ? <form className="flex h-full flex-col" onSubmit={submit}>{body}</form>
                : <div className="flex h-full flex-col">{body}</div>}
        </Drawer>
    );
}
