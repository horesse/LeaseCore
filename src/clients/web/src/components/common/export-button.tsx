import * as React from "react";
import { Download } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { Button } from "@/components/ui/button";

/** SRC-4: the register as it is filtered and sorted now, as an xlsx file; the server caps it at 10 000 rows. */
export function ExportButton({ onExport }: { onExport: () => Promise<void> }) {
    const toast = useToast();
    const [pending, setPending] = React.useState(false);
    const run = async () => {
        setPending(true);
        try {
            await onExport();
        } catch (error) {
            toast.error(error instanceof Error ? error.message : "Выгрузить не удалось");
        } finally {
            setPending(false);
        }
    };
    return (
        <Button variant="outline" pending={pending} onClick={() => void run()} data-testid="export-xlsx">
            <Download aria-hidden />
            Выгрузить в Excel
        </Button>
    );
}
