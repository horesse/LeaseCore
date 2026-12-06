import { useState } from "react";
import { useNavigate } from "@tanstack/react-router";
import { ApiError } from "@/api/client";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { FormPage } from "@/components/common/form-page";
import { FormSection } from "@/components/common/form-tabs";
import { Button, LinkButton } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { useToast } from "@/components/ui/notification";
import { Permissions, useSession } from "@/lib/session";
import { useUnsavedForm } from "@/lib/use-unsaved-form";
import { useProductMutations, useProducts } from "./api";

export function ProductFormPage({ source, version }: { source?: number; version?: number }) {
    const { has } = useSession();
    const products = useProducts();
    if (!has(Permissions.ProductWrite)) return <ErrorBanner error="У вас нет права создавать продукты." />;
    if (!source) return <ProductEditor />;
    if (products.isLoading) return <Skeleton className="m-6 h-24" />;
    const product = products.data?.find((item) => item.id === source);
    if (!product) return <ErrorBanner error={products.error ?? "Исходный продукт не найден."} />;
    return <ProductEditor source={{ id: product.id, name: product.name, version }} />;
}

function ProductEditor({ source }: { source?: { id: number; name: string; version?: number } }) {
    const navigate = useNavigate();
    const { create, copy } = useProductMutations();
    const toast = useToast();
    const initialName = source ? `${source.name} (копия)` : "";
    const [name, setName] = useState(initialName);
    const [code, setCode] = useState("");
    useUnsavedForm(name !== initialName || code !== "");
    const mutation = source ? copy : create;
    const errors = mutation.error instanceof ApiError ? mutation.error.fieldErrors : {};
    const title = source ? "Копировать продукт" : "Новый продукт";
    const saved = (product: { id: number; name: string }) => {

        toast.success(`Продукт «${product.name}» создан, версия 1 в черновике`);
        void navigate({ to: "/catalog/products/$productId", params: { productId: String(product.id) }, replace: true, ignoreBlocker: true });
    };

    return (
        <FormPage title={title}
            crumbs={[{ label: "Каталог" }, { label: "Продукты", to: "/catalog/products" }, { label: title }]}
            description={source ? `Новый продукт получит параметры, форму и правила версии ${source.version ?? "источника"}.`
                : "Условия, правила и форму заявления вы зададите в черновике версии 1."}
            onSubmit={(event) => {
                event.preventDefault();
                if (mutation.isPending) return;
                const form = { name, code };
                if (source) copy.mutate({ id: source.id, data: { ...form, fromVersion: source.version ?? null } }, { onSuccess: saved });
                else create.mutate({ data: form }, { onSuccess: saved });
            }}
            footer={<>
                {source
                    ? <LinkButton variant="outline" to="/catalog/products/$productId" params={{ productId: String(source.id) }}>Отмена</LinkButton>
                    : <LinkButton variant="outline" to="/catalog/products" search={{ q: undefined, page: undefined, size: undefined }}>Отмена</LinkButton>}
                <Button type="submit" pending={mutation.isPending}>{source ? "Копировать" : "Создать"}</Button>
            </>}
        >
            <div className="max-w-[640px]">
                <FormSection title="Основные сведения">
                    <ErrorBanner error={mutation.error instanceof ApiError && mutation.error.status === 400 ? null : mutation.error} />
                    <Field label="Наименование" htmlFor="product-name" error={errors.name}>
                        <Input id="product-name" value={name} onChange={(event) => setName(event.target.value)} required autoFocus />
                    </Field>
                    <Field label="Код" htmlFor="product-code" error={errors.code} hint="Латиница. Используется в формулах.">
                        <Input id="product-code" className="mono" value={code} onChange={(event) => setCode(event.target.value)} required />
                    </Field>
                </FormSection>
            </div>
        </FormPage>
    );
}
