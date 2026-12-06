import { Input } from "antd";
import type { ComponentProps } from "react";

export function Textarea({ ref, ...props }: ComponentProps<"textarea">) {
    return <Input.TextArea {...props} ref={(input) => {
        const element = input?.resizableTextArea?.textArea ?? null;
        if (typeof ref === "function") ref(element);
        else if (ref) ref.current = element;
    }} status={props["aria-invalid"] === true || props["aria-invalid"] === "true" ? "error" : undefined} />;
}
