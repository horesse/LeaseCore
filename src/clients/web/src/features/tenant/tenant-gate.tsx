import { useEffect, type ReactNode } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { ApiError, tenantEvents } from "@/api/client";
import { getTenantGetTenantQueryKey, useTenantGetTenant } from "@/api/generated/account/account";
import { TenantDisabled, TenantNotFound, TenantProvisioning, TenantUnreachable } from "./tenant-screens";

/** The company of the address, its status and plan (anonymous /api/tenant); asked again every few minutes. */
export function useTenant() {
    // During maintenance (a move of the company's database) the strip goes away soon after the platform finishes.
    return useTenantGetTenant({
        query: { staleTime: 60_000, refetchInterval: (query) => (query.state.data?.maintenance ? 15_000 : 5 * 60_000) },
    });
}

/**
 * Before the sign-in: the company of the address decides whether there is an app at all (docs/multitenancy.md). An
 * address of no company shows X4, a company being prepared X5 (asked again until it is ready), a closed one X1; a
 * working or suspended one goes on to the login. A refusal in the middle of the work («tenant-changed») asks again,
 * so the screen of the new status replaces the app.
 */
export function TenantGate({ children }: { children: ReactNode }) {
    const queryClient = useQueryClient();
    const tenant = useTenantGetTenant({
        query: {
            staleTime: 60_000,
            refetchInterval: (query) => (query.state.data?.status === "Provisioning" ? 10_000 : 5 * 60_000),
        },
    });

    useEffect(() => {
        const refresh = () => void queryClient.invalidateQueries({ queryKey: getTenantGetTenantQueryKey() });
        tenantEvents.addEventListener("tenant-changed", refresh);
        tenantEvents.addEventListener("read-only", refresh);
        return () => {
            tenantEvents.removeEventListener("tenant-changed", refresh);
            tenantEvents.removeEventListener("read-only", refresh);
        };
    }, [queryClient]);

    if (tenant.error instanceof ApiError && tenant.error.status === 404) return <TenantNotFound />;
    if (!tenant.data) {
        return tenant.error ? <TenantUnreachable onRetry={() => void tenant.refetch()} /> : null;
    }

    switch (tenant.data.status) {
        case "Provisioning":
            return <TenantProvisioning tenant={tenant.data} />;
        case "Disabled":
            return <TenantDisabled tenant={tenant.data} />;
        default:
            return children;
    }
}
