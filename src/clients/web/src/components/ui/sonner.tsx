import { Toaster as Sonner } from "sonner";
import { useTheme } from "@/lib/theme";

/** Success toasts top right, clear of the sticky action bars (design rules «Состояния и отклик»). */
export function Toaster() {
    const [theme] = useTheme();
    return <Sonner position="top-right" theme={theme} toastOptions={{ className: "font-sans text-sm" }} />;
}
