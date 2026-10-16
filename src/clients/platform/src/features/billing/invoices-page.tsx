import { useNavigate, useSearch } from "@tanstack/react-router";
import { useInvoiceList } from "@/api/generated/invoices/invoices";
import type { InvoiceStatus } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageTitle } from "@/components/common/page";
import { SearchInput } from "@/components/common/search-input";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { formatMoney } from "@/lib/format";
import { invoiceStatusNames } from "@/lib/labels";
import { useSession } from "@/lib/session";
import { InvoiceTable } from "./invoice-table";

export interface InvoicesSearch {
    status?: InvoiceStatus;
    overdue?: boolean;
    q?: string;
}

/** B4 «Счета»: every company's invoices for finance, the overdue first to chase. */
export function InvoicesPage() {
    const search = useSearch({ from: "/invoices" });
    const navigate = useNavigate({ from: "/invoices" });
    const session = useSession();
    const invoices = useInvoiceList({
        status: search.status,
        overdue: search.overdue,
    });
    const q = search.q?.trim().toLowerCase();
    const rows = (invoices.data ?? []).filter(
        (i) => !q || i.number.toLowerCase().includes(q) || i.tenantName.toLowerCase().includes(q) || i.tenantId.includes(q),
    );
    const unpaid = rows.filter((i) => i.status === "Issued");
    const filter = search.overdue ? "overdue" : (search.status ?? "");

    return (
        <div className="flex flex-col pb-8">
            <PageTitle title="Счета" />
            <div className="flex flex-col gap-4 px-6">
                <div className="flex items-center gap-3">
                    <SearchInput
                        value={search.q ?? ""}
                        onChange={(e) =>
                            void navigate({
                                search: (s) => ({
                                    ...s,
                                    q: e.target.value || undefined,
                                }),
                                replace: true,
                            })
                        }
                        placeholder="Номер счёта или арендатор"
                        className="w-80"
                    />
                    <NativeSelect
                        dense
                        aria-label="Статус счёта"
                        className="w-48"
                        value={filter}
                        onChange={(e) => {
                            const v = e.target.value;
                            void navigate({
                                search: (s) => ({
                                    ...s,
                                    overdue: v === "overdue" ? true : undefined,
                                    status: v && v !== "overdue" ? (v as InvoiceStatus) : undefined,
                                }),
                            });
                        }}
                    >
                        <option value="">Все статусы</option>
                        <option value="overdue">Просрочены</option>
                        {Object.entries(invoiceStatusNames).map(([value, name]) => (
                            <option key={value} value={value}>
                                {name}
                            </option>
                        ))}
                    </NativeSelect>
                    <span className="ml-auto text-[13px] text-muted-foreground">
                        {unpaid.length > 0
                            ? `к оплате ${formatMoney(unpaid.reduce((sum, i) => sum + i.total, 0))} BYN в ${unpaid.length} сч.`
                            : `${rows.length} сч.`}
                    </span>
                </div>
                <ErrorBanner error={invoices.error} />
                {invoices.isLoading ? <Skeleton className="h-64 rounded-lg" /> : <InvoiceTable invoices={rows} showTenant canPay={session.subscriptions} />}
                <p className="text-xs text-muted-foreground">
                    Счета выставляются 1-го числа за текущий месяц, с НДС 20%. После срока оплаты компания уходит в льготный период, после него
                    приостанавливается.
                </p>
            </div>
        </div>
    );
}
