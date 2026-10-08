import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { PartyPicker } from "@/components/common/party-picker";
import { useProducts } from "@/features/products/api";
import { useApplicationMutations } from "./api";

/** APP-1: a new application takes the product version in force today; the rest is filled on the application page. */
export function NewApplicationPage() {
    const navigate = useNavigate();
    const products = useProducts();
    const { create } = useApplicationMutations();
    const [productId, setProductId] = React.useState<number | null>(null);
    // PER-1: «Новое заявление» on a party card comes with the client chosen.
    const { client } = useSearch({ from: "/applications/new" }) as { client?: number };
    const [clientId, setClientId] = React.useState<number | null>(client ?? null);
    const available = (products.data ?? []).filter((p) => p.activeVersionId != null);
    const product = available.find((p) => p.id === productId);

    return (
        <>
            <Breadcrumbs items={[{ label: "Заявления", to: "/applications" }, { label: "Новое заявление" }]} />
            <PageTitle title="Новое заявление" />
            <div className="flex max-w-xl flex-col gap-4 px-6 pb-6">
                <ErrorBanner error={products.error ?? create.error} />
                <Field label="Продукт" htmlFor="new-product" hint={product ? `Заявление будет по версии ${product.activeVersion}, действующей сегодня. Версия не меняется сама.` : undefined}>
                    <NativeSelect id="new-product" value={productId ? String(productId) : ""} onChange={(e) => setProductId(e.target.value ? Number(e.target.value) : null)}>
                        <option value="">Выберите продукт</option>
                        {available.map((p) => (
                            <option key={p.id} value={p.id}>
                                {p.name}
                            </option>
                        ))}
                    </NativeSelect>
                </Field>
                <Field label="Клиент" htmlFor="new-client" hint="Можно выбрать позже, черновик сохраняется неполным.">
                    <PartyPicker id="new-client" label="Клиент" fit="Client" value={clientId} onChange={setClientId} />
                </Field>
                <div className="flex gap-2">
                    <Button
                        disabled={!productId || create.isPending}
                        onClick={() =>
                            create.mutate(
                                { data: { productId: productId!, document: { client: { partyId: clientId }, items: [], terms: null, participants: [], files: [], extra: null } } },
                                { onSuccess: (a) => void navigate({ to: "/applications/$applicationId", params: { applicationId: String(a.id) } }) },
                            )
                        }
                    >
                        Создать заявление
                    </Button>
                    <Button variant="outline" asChild>
                        <Link to="/applications">Отмена</Link>
                    </Button>
                </div>
            </div>
        </>
    );
}
