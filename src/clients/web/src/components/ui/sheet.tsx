import * as React from "react";
import { Dialog as SheetPrimitive } from "radix-ui";
import { X } from "lucide-react";
import { cn } from "@/lib/utils";

// Side panel for short records (design rules «Создание и редактирование»): 520 px on the right, list stays visible.

export const Sheet = SheetPrimitive.Root;
export const SheetTrigger = SheetPrimitive.Trigger;
export const SheetClose = SheetPrimitive.Close;

export function SheetContent({
    className,
    children,
    width = 520,
    ...props
}: React.ComponentProps<typeof SheetPrimitive.Content> & { width?: number }) {
    return (
        <SheetPrimitive.Portal>
            <SheetPrimitive.Overlay className="fixed inset-0 z-40 bg-zinc-950/20 dark:bg-black/50" />
            <SheetPrimitive.Content
                data-slot="sheet-content"
                style={{ width }}
                className={cn("fixed inset-y-0 right-0 z-50 flex flex-col border-l bg-background shadow-[-12px_0_32px_rgba(0,0,0,0.08)] outline-none", className)}
                {...props}
            >
                {children}
                <SheetPrimitive.Close
                    aria-label="Закрыть панель"
                    className="absolute top-4 right-4 flex size-8 items-center justify-center rounded-md text-muted-foreground hover:bg-accent"
                >
                    <X className="size-4" />
                </SheetPrimitive.Close>
            </SheetPrimitive.Content>
        </SheetPrimitive.Portal>
    );
}

export function SheetHeader({ className, ...props }: React.ComponentProps<"div">) {
    return <div className={cn("flex flex-col gap-1 border-b px-6 pt-5 pb-4 pr-14", className)} {...props} />;
}

export function SheetTitle({ className, ...props }: React.ComponentProps<typeof SheetPrimitive.Title>) {
    return <SheetPrimitive.Title className={cn("text-lg font-semibold tracking-tight", className)} {...props} />;
}

export function SheetDescription({ className, ...props }: React.ComponentProps<typeof SheetPrimitive.Description>) {
    return <SheetPrimitive.Description className={cn("text-[13px] text-muted-foreground", className)} {...props} />;
}

export function SheetBody({ className, ...props }: React.ComponentProps<"div">) {
    return <div className={cn("flex flex-1 flex-col gap-4 overflow-auto px-6 py-5", className)} {...props} />;
}

export function SheetFooter({ className, ...props }: React.ComponentProps<"div">) {
    return <div className={cn("flex items-center justify-end gap-2 border-t px-6 py-3.5", className)} {...props} />;
}
