import { createElement, useRef } from "react";
import { App } from "antd";
import { useBlocker } from "@tanstack/react-router";
import { TriangleAlert } from "lucide-react";

export function useUnsavedForm(dirty: boolean, ignoreSamePath = false) {
    const { modal } = App.useApp();
    const allowNextNavigation = useRef(false);
    useBlocker({
        shouldBlockFn: ({ current, next }) => {
            if (allowNextNavigation.current) {
                allowNextNavigation.current = false;
                return false;
            }
            if (!dirty || (ignoreSamePath && current.pathname === next.pathname)) return false;
            return new Promise<boolean>((resolve) => {
                modal.confirm({
                    title: "Уйти без сохранения?",
                    content: "Изменения в форме не сохранены.",
                    icon: createElement(TriangleAlert, { size: 18 }),
                    okText: "Уйти",
                    okButtonProps: { danger: true },
                    cancelText: "Остаться",
                    centered: true,
                    className: "aegis-confirm",
                    width: 440,
                    autoFocusButton: "cancel",
                    onOk: () => resolve(false),
                    onCancel: () => resolve(true),
                });
            });
        },
        enableBeforeUnload: () => dirty && !allowNextNavigation.current,
    });
    return () => { allowNextNavigation.current = true; };
}
