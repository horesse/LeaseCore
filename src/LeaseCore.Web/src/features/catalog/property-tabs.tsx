import { TabLinks } from "@/components/common/page";

/**
 * «Имущество» (вне ТЗ: redesign): asset types and the characteristics library are one catalog section with two tabs,
 * so what a product finances is found in one place.
 */
export function PropertyTabs() {
    return (
        <TabLinks
            label="Имущество"
            items={[
                { label: "Виды имущества", to: "/catalog/asset-types", exact: false },
                { label: "Библиотека характеристик", to: "/catalog/characteristics" },
            ]}
        />
    );
}
