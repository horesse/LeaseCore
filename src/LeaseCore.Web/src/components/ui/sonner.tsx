import { Toaster as Sonner } from "sonner";

/** Success toasts top right, clear of the sticky action bars (design rules «Состояния и отклик»). */
export function Toaster() {
    return <Sonner position="top-right" toastOptions={{ className: "font-sans text-sm" }} />;
}
