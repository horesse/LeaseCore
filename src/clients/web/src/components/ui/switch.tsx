import { Switch as AntSwitch, type SwitchProps } from "antd";

export function Switch({ onCheckedChange, ...props }: Omit<SwitchProps, "onChange"> & { onCheckedChange?: (checked: boolean) => void }) {
    return <AntSwitch {...props} onChange={onCheckedChange} />;
}
