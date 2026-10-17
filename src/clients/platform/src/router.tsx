import { createRootRoute, createRoute, createRouter } from "@tanstack/react-router";
import type { TenantStatus } from "@/api/generated/model";
import { AppShell, NotFound } from "@/components/layout/app-shell";
import { OverviewPage } from "@/features/overview/overview-page";
import { TenantsPage } from "@/features/tenants/tenants-page";
import { TenantPage, tenantTabs, type TenantTab } from "@/features/tenants/tenant-page";
import { NewTenantPage } from "@/features/tenants/new-tenant-page";
import { PlansPage } from "@/features/plans/plans-page";
import { PlanPage } from "@/features/plans/plan-page";
import { FeaturesPage } from "@/features/features/features-page";
import { JournalPage } from "@/features/journal/journal-page";
import { InvoicesPage, type InvoicesSearch } from "@/features/billing/invoices-page";
import { InvoicePage } from "@/features/billing/invoice-page";
import { ClustersPage, isClusterTier, type ClustersSearch } from "@/features/clusters/clusters-page";
import { ClusterPage, clusterTabs, type ClusterTab } from "@/features/clusters/cluster-page";
import { invoiceStatusNames, statusNames } from "@/lib/labels";

const text = (value: unknown) => (typeof value === "string" && value.length > 0 ? value : undefined);

const rootRoute = createRootRoute({ component: AppShell, notFoundComponent: NotFound });

const overviewRoute = createRoute({ getParentRoute: () => rootRoute, path: "/", component: OverviewPage });

export interface TenantsSearch {
    q?: string;
    status?: TenantStatus;
    plan?: string;
}

const tenantsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/tenants",
    validateSearch: (s: Record<string, unknown>): TenantsSearch => ({
        q: text(s.q),
        status: typeof s.status === "string" && s.status in statusNames ? (s.status as TenantStatus) : undefined,
        plan: text(s.plan),
    }),
    component: TenantsPage,
});

const newTenantRoute = createRoute({ getParentRoute: () => rootRoute, path: "/tenants/new", component: NewTenantPage });

const tenantRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/tenants/$id",
    validateSearch: (s: Record<string, unknown>): { tab?: TenantTab } => ({
        tab: tenantTabs.some((t) => t.id === s.tab) ? (s.tab as TenantTab) : undefined,
    }),
    component: TenantPage,
});

const plansRoute = createRoute({ getParentRoute: () => rootRoute, path: "/plans", component: PlansPage });
const planRoute = createRoute({ getParentRoute: () => rootRoute, path: "/plans/$code", component: PlanPage });
const featuresRoute = createRoute({ getParentRoute: () => rootRoute, path: "/features", component: FeaturesPage });

const invoicesRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/invoices",
    validateSearch: (s: Record<string, unknown>): InvoicesSearch => ({
        status: typeof s.status === "string" && s.status in invoiceStatusNames ? (s.status as InvoicesSearch["status"]) : undefined,
        overdue: s.overdue === true || s.overdue === "true" ? true : undefined,
        q: text(s.q),
    }),
    component: InvoicesPage,
});

const invoiceRoute = createRoute({ getParentRoute: () => rootRoute, path: "/invoices/$number", component: InvoicePage });

const journalRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/journal",
    validateSearch: (s: Record<string, unknown>): { tenant?: string; actor?: string } => ({ tenant: text(s.tenant), actor: text(s.actor) }),
    component: JournalPage,
});

const clustersRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/clusters",
    validateSearch: (s: Record<string, unknown>): ClustersSearch => ({ tier: isClusterTier(s.tier) ? s.tier : undefined }),
    component: ClustersPage,
});

const clusterRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/clusters/$id",
    validateSearch: (s: Record<string, unknown>): { tab?: ClusterTab } => ({
        tab: clusterTabs.some((t) => t.id === s.tab) ? (s.tab as ClusterTab) : undefined,
    }),
    component: ClusterPage,
});

const routeTree = rootRoute.addChildren([
    overviewRoute,
    tenantsRoute,
    newTenantRoute,
    tenantRoute,
    plansRoute,
    planRoute,
    featuresRoute,
    invoicesRoute,
    invoiceRoute,
    clustersRoute,
    clusterRoute,
    journalRoute,
]);

export function createAppRouter() {
    return createRouter({ routeTree, defaultPreload: false, scrollRestoration: true });
}

declare module "@tanstack/react-router" {
    interface Register {
        router: ReturnType<typeof createAppRouter>;
    }
}
