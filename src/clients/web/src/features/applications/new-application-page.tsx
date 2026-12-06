import { useState } from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { Button, LinkButton } from "@/components/ui/button";
import { SelectField } from "@/components/ui/select-field";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { FormPage } from "@/components/common/form-page";
import { FormSection } from "@/components/common/form-tabs";
import { PartyPicker } from "@/components/common/party-picker";
import { useProducts } from "@/features/products/api";
import { useUnsavedForm } from "@/lib/use-unsaved-form";
import { useApplicationMutations } from "./api";

export function NewApplicationPage() {
    const navigate = useNavigate();
    const products = useProducts();
    const { create } = useApplicationMutations();
    const { client } = useSearch({ from: "/applications/new" });
    const [productId, setProductId] = useState<number | null>(null);
    const [clientId, setClientId] = useState<number | null>(client ?? null);
    useUnsavedForm(productId !== null || clientId !== (client ?? null));

    const available = (products.data ?? []).filter((product) => product.activeVersionId != null);
    const product = available.find((entry) => entry.id === productId);
    return (
        <FormPage title="Новое заявление" crumbs={[{ label: "Заявления", to: "/applications" }, { label: "Новое заявление" }]}
            onSubmit={(event) => {
                event.preventDefault();
                if (productId === null || create.isPending) return;
                create.mutate(
                    { data: { productId, document: { client: { partyId: clientId }, items: [], terms: null, participants: [], files: [], extra: null } } },
                    { onSuccess: (application) => void navigate({
                        to: "/applications/$applicationId", params: { applicationId: String(application.id) }, ignoreBlocker: true,
                    }) },
                );
            }}
            footer={<>
                <LinkButton variant="outline" to="/applications">Отмена</LinkButton>
                <Button type="submit" disabled={!productId} pending={create.isPending}>Создать заявление</Button>
            </>}
        >
            <div className="max-w-[640px]">
                <FormSection title="Основные сведения">
                    <ErrorBanner error={products.error ?? create.error} />
                    <Field label="Продукт *" htmlFor="new-product"
                        hint={product ? `Заявление будет по версии ${product.activeVersion}, действующей сегодня.` : undefined}>
                        <SelectField id="new-product" value={productId ?? ""} onChange={(selection) => setProductId(selection ? Number(selection) : null)}>
                            <option value="">Выберите продукт</option>
                            {available.map((entry) => <option key={entry.id} value={entry.id}>{entry.name}</option>)}
                        </SelectField>
                    </Field>
                    <Field label="Клиент" htmlFor="new-client" hint="Клиента можно выбрать после создания черновика.">
                        <PartyPicker id="new-client" label="Клиент" fit="Client" value={clientId} onChange={setClientId} />
                    </Field>
                </FormSection>
            </div>
        </FormPage>
    );
}
