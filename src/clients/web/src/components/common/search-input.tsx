import type { ComponentProps } from "react";
import { Search } from "lucide-react";
import { Input } from "@/components/ui/input";

export function SearchInput(props: ComponentProps<typeof Input>) {
    return <Input type="search" size="small" prefix={<Search size={16} className="text-muted-foreground" aria-hidden />} {...props} />;
}
