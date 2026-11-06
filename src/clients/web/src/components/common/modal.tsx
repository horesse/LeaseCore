import * as React from "react";
import { X } from "lucide-react";
import { Dialog as DialogPrimitive } from "radix-ui";
import { cn } from "@/lib/utils";

const widths = { confirm: "w-[440px]", short: "w-[560px]", card: "w-[720px]", wide: "w-[880px]" } as const;

/**
 * Design canvas «LeaseCore · новая навигация»: a modal for a short action in one of three widths (440 confirm, 560 short,
 * 720 small card): title and subtitle with a cross, the body, and the buttons under a line.
 */
export function Modal({
    open,
    onClose,
    title,
    description,
    size = "short",
    footer,
    children,
    onSubmit,
}: {
    open: boolean;
    onClose: () => void;
    title: React.ReactNode;
    description?: React.ReactNode;
    size?: keyof typeof widths;
    footer: React.ReactNode;
    children: React.ReactNode;
    /** The body and the buttons are a form: Enter submits it. */
    onSubmit?: () => void;
}) {
    const Body = onSubmit ? "form" : "div";
    return (
        <DialogPrimitive.Root open={open} onOpenChange={(o) => !o && onClose()}>
            <DialogPrimitive.Portal>
                <DialogPrimitive.Overlay className="fixed inset-0 z-40 bg-zinc-950/40 dark:bg-black/60" />
                <DialogPrimitive.Content
                    className={cn(
                        "fixed top-1/2 left-1/2 z-50 flex max-h-[calc(100vh-48px)] max-w-[calc(100vw-32px)] -translate-x-1/2 -translate-y-1/2 flex-col rounded-2xl border bg-background shadow-2xl outline-none",
                        widths[size],
                    )}
                >
                    <Body
                        className="flex min-h-0 flex-col"
                        onSubmit={
                            onSubmit
                                ? (e: React.FormEvent) => {
                                      e.preventDefault();
                                      onSubmit();
                                  }
                                : undefined
                        }
                    >
                        <div className="flex items-start justify-between gap-4 px-6 pt-6 pb-4">
                            <div className="flex min-w-0 flex-col gap-1">
                                <DialogPrimitive.Title className="text-lg font-semibold tracking-tight">{title}</DialogPrimitive.Title>
                                {description ? (
                                    <DialogPrimitive.Description className="text-[13px] text-muted-foreground">{description}</DialogPrimitive.Description>
                                ) : (
                                    <DialogPrimitive.Description className="sr-only">{typeof title === "string" ? title : ""}</DialogPrimitive.Description>
                                )}
                            </div>
                            <DialogPrimitive.Close
                                aria-label="Закрыть"
                                className="-mr-1.5 flex size-8 shrink-0 items-center justify-center rounded-md text-zinc-600 outline-none hover:bg-zinc-100 focus-visible:ring-[3px] focus-visible:ring-ring/50"
                            >
                                <X className="size-[18px]" aria-hidden />
                            </DialogPrimitive.Close>
                        </div>
                        <div className="flex min-h-0 flex-col gap-4 overflow-y-auto px-6 pb-5">{children}</div>
                        <div className="flex items-center justify-end gap-2 border-t px-6 py-4">{footer}</div>
                    </Body>
                </DialogPrimitive.Content>
            </DialogPrimitive.Portal>
        </DialogPrimitive.Root>
    );
}
