import { SectionPanel } from "@/components/common/page-header";
import * as React from "react";
import { Skeleton } from "@/components/ui/skeleton";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Pagination } from "@/components/common/pagination";
import { useLetters } from "./api";
import { LetterModal } from "./letter-modal";
import { LettersTable } from "./letters-table";

/** Contract → «Письма»: what the client got on this contract and what was cancelled, from the journal of informing. */
export function ContractLetters({ contractId }: { contractId: number }) {
    const [page, setPage] = React.useState(1);
    const [open, setOpen] = React.useState<number>();
    const letters = useLetters({ contractId, page }, 20);
    return (
        <SectionPanel title="Письма по договору">
            <ErrorBanner error={letters.error} />
            {letters.isLoading ? (
                <Skeleton className="h-32" />
            ) : letters.data && letters.data.items.length > 0 ? (
                <LettersTable letters={letters.data.items} showContract={false} onOpen={setOpen} />
            ) : (
                <EmptyState title="Писем по договору не было">Письма клиенту настраиваются в разделе «Информирование».</EmptyState>
            )}
            <Pagination total={letters.data?.total ?? 0} page={page} size={20} onPage={setPage} />
            {open !== undefined && <LetterModal letterId={open} onClose={() => setOpen(undefined)} />}
        </SectionPanel>
    );
}
