import { Toaster as Sonner } from "sonner";

/** Success toasts bottom right (design rules «Состояния и отклик»). */
export function Toaster() {
    return <Sonner position="bottom-right" toastOptions={{ className: "font-sans text-sm" }} />;
}
