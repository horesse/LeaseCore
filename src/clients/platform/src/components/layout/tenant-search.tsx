import * as React from "react";
import { useNavigate } from "@tanstack/react-router";
import { SearchInput } from "@/components/common/search-input";

/** The search of the header: a code or a name opens the list of companies filtered by it. */
export function TenantSearch() {
    const navigate = useNavigate();
    const [text, setText] = React.useState("");
    return (
        <form
            role="search"
            className="w-[360px]"
            onSubmit={(e) => {
                e.preventDefault();
                void navigate({ to: "/tenants", search: { q: text.trim() || undefined } });
            }}
        >
            <SearchInput aria-label="Поиск арендатора" placeholder="Арендатор: код или название" value={text} onChange={(e) => setText(e.target.value)} />
        </form>
    );
}
