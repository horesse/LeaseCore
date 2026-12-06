import { App, Button } from "antd";
import { CircleCheck, CircleX, TriangleAlert } from "lucide-react";

interface ToastOptions {
    description?: string;
    duration?: number;
    action?: { label: string; onClick: () => void };
}

export function useToast() {
    const { notification } = App.useApp();

    function show(type: "success" | "warning" | "error", message: string, options?: ToastOptions) {
        const Icon = type === "success" ? CircleCheck : type === "error" ? CircleX : TriangleAlert;
        const action = options?.action;
        notification[type]({
            message,
            icon: <Icon size={18} />,
            description: options?.description && <span className="whitespace-pre-line">{options.description}</span>,
            duration: (options?.duration ?? 4500) / 1000,
            actions: action && <Button size="small" onClick={action.onClick}>{action.label}</Button>,
        });
    }

    return {
        success: (message: string, options?: ToastOptions) => show("success", message, options),
        warning: (message: string, options?: ToastOptions) => show("warning", message, options),
        error: (message: string, options?: ToastOptions) => show("error", message, options),
    };
}
