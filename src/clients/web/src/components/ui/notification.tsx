import { App } from "antd";
import { CircleCheck, CircleX, TriangleAlert, X } from "lucide-react";
import { Button } from "./button";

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
            className: "aegis-toast",
            message,
            icon: <Icon size={16} aria-hidden />,
            closable: { closeIcon: <X size={14} aria-hidden />, "aria-label": "Закрыть уведомление" },
            description: options?.description,
            duration: (options?.duration ?? 4500) / 1000,
            actions: action && <Button variant="outline" size="sm" onClick={action.onClick}>{action.label}</Button>,
        });
    }

    return {
        success: (message: string, options?: ToastOptions) => show("success", message, options),
        warning: (message: string, options?: ToastOptions) => show("warning", message, options),
        error: (message: string, options?: ToastOptions) => show("error", message, options),
    };
}
