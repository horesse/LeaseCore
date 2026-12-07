import { registerPageSize } from "@/components/common/pagination";
import { ProductFormPage } from "@/features/products/product-form-page";
import { createRootRoute, createRoute, createRouter, redirect } from "@tanstack/react-router";
import { AppShell, Home, NotFound } from "@/components/layout/app-shell";
import { AccountsPage, type AccountsSearch } from "@/features/admin/accounts-page";
import { AccountPage } from "@/features/admin/account-page";
import { AdminHome } from "@/features/admin/admin-layout";
import { DirectoryPage } from "@/features/admin/directory-page";
import { PrivacyPolicyPage } from "@/features/admin/privacy-policy-page";
import { PrivacyRequestsPage } from "@/features/admin/privacy-requests-page";
import { AccountSecurityPage } from "@/features/account/security-page";
import { RolesPage } from "@/features/admin/roles-page";
import { RolePage } from "@/features/admin/role-page";
import { AssignmentsPage, type AssignmentsSearch } from "@/features/admin/assignments-page";
import { RequestsPage, type RequestsSearch } from "@/features/admin/requests-page";
import { AuditPage } from "@/features/audit/audit-page";
import type { AuditSearch } from "@/features/audit/api";
import { DictionariesIndex, DictionaryPage } from "@/features/reference/dictionaries-page";
import { NsiHome } from "@/features/reference/nsi-layout";
import { ExchangeRatesPage } from "@/features/reference/exchange-rates-page";
import { CalendarPage } from "@/features/reference/calendar-page";
import { RateIndexesPage } from "@/features/reference/rate-indexes-page";
import { CharacteristicFormPage, CharacteristicsPage } from "@/features/catalog/characteristics-page";
import { AssetTypesPage } from "@/features/catalog/asset-types-page";
import { ProductsPage } from "@/features/products/products-page";
import { ProductPage, type ProductTab } from "@/features/products/product-page";
import { AllPartiesPage, ClientsPage, PartnersPage } from "@/features/parties/registers";
import { PartyPage, type PartyTab } from "@/features/parties/party-page";
import { EditPartyPage, NewPartyPage, type NewPartyRole } from "@/features/parties/party-editor";
import { NewClientPage, NewPartnerPage } from "@/features/parties/role-pages";
import { NewOrgEmployeePage, OrgEmployeePage } from "@/features/parties/org-employee-page";
import { StructurePage, type StructureSearch } from "@/features/structure/structure-page";
import { HirePage } from "@/features/structure/hire-page";
import { EmployeePage } from "@/features/structure/employee-page";
import { DealsPage } from "@/features/deals/deals-page";
import type { DealsFilter } from "@/features/deals/api";
import { ApplicationsPage } from "@/features/applications/applications-page";
import { NewApplicationPage } from "@/features/applications/new-application-page";
import { ApplicationPage } from "@/features/applications/application-page";
import { ContractsPage } from "@/features/contracts/contracts-page";
import { TemplatesPage } from "@/features/documents/templates-page";
import type { DocumentType } from "@/features/documents/api";
import type { CharacteristicFilter, ContractSearch, ContractSort } from "@/features/search/api";
import { ContractPage, type ContractTab } from "@/features/contracts/contract-page";
import { DraftPage } from "@/features/contracts/draft-page";
import { PaymentsPage } from "@/features/billing/payments-page";
import { OverduePage } from "@/features/billing/overdue-page";
import { PortfolioPage } from "@/features/billing/portfolio-page";
import { AssetPage } from "@/features/assets/asset-page";
import { AssetsPage } from "@/features/assets/assets-page";
import { CreditPage } from "@/features/credit/credit-page";
import { DossierPage } from "@/features/credit/dossier-page";
import { SubscriptionsPage, type SubscriptionsSearch } from "@/features/informing/subscriptions-page";
import { OverviewPage, type OverviewSearch } from "@/features/informing/overview-page";
import { InformingTemplatesPage, type TemplatesSearch } from "@/features/informing/templates-page";
import { TemplatePage } from "@/features/informing/template-page";
import { LettersPage } from "@/features/informing/letters-page";
import { InformingSettingsPage } from "@/features/informing/settings-page";
import type { InformingEvent, LetterStatus, LettersSearch } from "@/features/informing/api";
import type { AccountKind, AccountStatus, AssignmentTab, AuditAction, AuditSection, ComplianceStatus, ContractStatus, DeliveryMode, PartnerKind, PartyRoleKind } from "@/api/generated/model";
import type { PaymentSort, PaymentState, PaymentsSearch } from "@/features/billing/api";
import type { PartiesFilter, PartySort } from "@/features/parties/api";
import { applicationStages, type ApplicationSort, type ApplicationStage, type ApplicationsFilter } from "@/features/applications/api";

const text = (value: unknown) => (typeof value === "string" && value.length > 0 ? value : undefined);
const page = (value: unknown) => (Number(value) > 1 ? Math.floor(Number(value)) : undefined);
const id = (value: unknown) => (Number(value) > 0 ? Number(value) : undefined);

const rootRoute = createRootRoute({ component: AppShell, notFoundComponent: NotFound });

const indexRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/",
    component: Home,
});

const nsiRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/reference",
    component: NsiHome,
});

const dictionariesRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/reference/dictionaries",
    component: DictionariesIndex,
});

const dictionaryRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/reference/dictionaries/$code",
    validateSearch: (s: Record<string, unknown>): { find?: string; state?: "active" | "upcoming" | "archived"; page?: number } => ({
        find: text(s.find),
        state: oneOf(["active", "upcoming", "archived"] as const, s.state),
        page: page(s.page),
    }),
    component: function DictionaryRoute() {
        const { code } = dictionaryRoute.useParams();
        return <DictionaryPage code={code} />;
    },
});

const ratesRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/reference/rates",
    validateSearch: (s: Record<string, unknown>): { view?: "history"; date?: string; from?: string; to?: string; q?: string; source?: "Nbrb" | "Manual"; page?: number } => ({
        view: oneOf(["history"] as const, s.view),
        date: text(s.date),
        from: text(s.from),
        to: text(s.to),
        q: text(s.q),
        source: oneOf(["Nbrb", "Manual"] as const, s.source),
        page: page(s.page),
    }),
    component: ExchangeRatesPage,
});

const calendarRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/reference/calendar",
    validateSearch: (s: Record<string, unknown>): { year?: number } => ({ year: id(s.year) }),
    component: CalendarPage,
});

const rateIndexesRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/reference/indexes",
    validateSearch: (s: Record<string, unknown>): { index?: string } => ({ index: text(s.index) }),
    component: RateIndexesPage,
});

const characteristicsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/catalog/characteristics",
    validateSearch: (s: Record<string, unknown>): { q?: string; type?: string; archived?: boolean; page?: number } => ({
        q: text(s.q),
        type: text(s.type),
        archived: s.archived === true || s.archived === "true" ? true : undefined,
        page: page(s.page),
    }),
    component: CharacteristicsPage,
});

const newCharacteristicRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/catalog/characteristics/new",
    component: CharacteristicFormPage,
});

const characteristicRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/catalog/characteristics/$characteristicId",
    component: function CharacteristicRoute() {
        const { characteristicId } = characteristicRoute.useParams();
        return <CharacteristicFormPage key={characteristicId} characteristicId={Number(characteristicId)} />;
    },
});

const assetTypesRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/catalog/asset-types",
    validateSearch: (s: Record<string, unknown>): { q?: string } => ({ q: text(s.q) }),
    component: () => <AssetTypesPage />,
});

const assetTypeRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/catalog/asset-types/$typeId",
    validateSearch: (s: Record<string, unknown>): { q?: string; tab?: "schema" | "versions" } => ({
        q: text(s.q),
        tab: s.tab === "versions" ? "versions" : undefined,
    }),
    component: function AssetTypeRoute() {
        const { typeId } = assetTypeRoute.useParams();
        return <AssetTypesPage typeId={Number(typeId)} />;
    },
});

const productsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/catalog/products",
    validateSearch: (s: Record<string, unknown>) => ({ q: text(s.q), page: page(s.page), size: registerPageSize(s.size) }),
    component: ProductsPage,
});

const newProductRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/catalog/products/new",
    validateSearch: (s: Record<string, unknown>) => ({ source: id(s.source), version: id(s.version) }),
    component: function NewProductRoute() {
        const { source, version } = newProductRoute.useSearch();
        return <ProductFormPage key={source ?? "new"} source={source} version={version} />;
    },
});

const productTabs: ProductTab[] = ["passport", "assets", "pricing", "rules", "form", "versions", "informing", "payment"];

const productRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/catalog/products/$productId",
    validateSearch: (s: Record<string, unknown>): { tab?: ProductTab; v?: number } => ({
        tab: productTabs.includes(s.tab as ProductTab) && s.tab !== "passport" ? (s.tab as ProductTab) : undefined,
        v: id(s.v),
    }),
    component: function ProductRoute() {
        const { productId } = productRoute.useParams();
        return <ProductPage productId={Number(productId)} />;
    },
});

const documentTypes: DocumentType[] = ["Contract", "SupplementaryAgreement", "Schedule"];

const templatesRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/catalog/templates",
    validateSearch: (s: Record<string, unknown>): { type?: DocumentType; product?: number } => ({
        type: documentTypes.includes(s.type as DocumentType) ? (s.type as DocumentType) : undefined,
        product: id(s.product),
    }),
    component: TemplatesPage,
});

const partySorts: PartySort[] = ["name", "unp", "kind"];
const partyRoles: PartyRoleKind[] = ["Client", "Partner", "Employee"];
const partnerKinds: PartnerKind[] = ["Supplier", "Agent"];
const complianceStatuses: ComplianceStatus[] = ["NotChecked", "Approved", "ManualReview", "Rejected"];
const partyTabs: PartyTab[] = ["overview", "contracts", "applications", "details", "employees", "files", "history"];
const newPartyRoles: NewPartyRole[] = ["Client", "Supplier", "Agent"];

/** The registers' filters; the role is the page's own («Клиенты», «Партнёры»), so it is read only on «Все лица». */
const partiesSearch = (s: Record<string, unknown>): PartiesFilter => ({
    q: text(s.q),
    kind: text(s.kind),
    compliance: complianceStatuses.includes(s.compliance as ComplianceStatus) ? (s.compliance as ComplianceStatus) : undefined,
    partnerKind: partnerKinds.includes(s.partnerKind as PartnerKind) ? (s.partnerKind as PartnerKind) : undefined,
    unit: id(s.unit),
    city: text(s.city),
    overdue: s.overdue === true || s.overdue === "true" ? true : undefined,
    sort: partySorts.includes(s.sort as PartySort) ? (s.sort as PartySort) : undefined,
    desc: s.desc === true || s.desc === "true" ? true : undefined,
    page: page(s.page),
});

const partiesRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/parties",
    validateSearch: (s: Record<string, unknown>): PartiesFilter => ({
        ...partiesSearch(s),
        role: partyRoles.includes(s.role as PartyRoleKind) ? (s.role as PartyRoleKind) : undefined,
    }),
    // Older links filtered the one register by role; «Клиенты» and «Партнёры» are pages of their own now.
    beforeLoad: ({ search }) => {
        if (search.role === "Client") throw redirect({ to: "/clients", search: { ...search, role: undefined } as never, replace: true });
        if (search.role === "Partner") throw redirect({ to: "/partners", search: { ...search, role: undefined } as never, replace: true });
    },
    component: AllPartiesPage,
});

const clientsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/clients",
    validateSearch: (s: Record<string, unknown>): PartiesFilter => ({ ...partiesSearch(s), scope: s.scope === "company" ? "company" : undefined }),
    component: ClientsPage,
});

const partnersRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/partners",
    validateSearch: partiesSearch,
    component: PartnersPage,
});

const newClientRoute = createRoute({ getParentRoute: () => rootRoute, path: "/clients/new", component: NewClientPage });
const newPartnerRoute = createRoute({ getParentRoute: () => rootRoute, path: "/partners/new", component: NewPartnerPage });

const newPartyRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/parties/new",
    validateSearch: (s: Record<string, unknown>): { kind?: string; role?: NewPartyRole } => ({
        kind: text(s.kind),
        role: newPartyRoles.includes(s.role as NewPartyRole) ? (s.role as NewPartyRole) : undefined,
    }),
    component: NewPartyPage,
});

const partyRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/parties/$partyId",
    validateSearch: (s: Record<string, unknown>): { tab?: PartyTab; asOf?: string } => ({
        tab: partyTabs.includes(s.tab as PartyTab) && s.tab !== "overview" ? (s.tab as PartyTab) : undefined,
        asOf: text(s.asOf),
    }),
    component: function PartyRoute() {
        const { partyId } = partyRoute.useParams();
        return <PartyPage partyId={Number(partyId)} />;
    },
});

const editPartyRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/parties/$partyId/edit",
    component: function EditPartyRoute() {
        const { partyId } = editPartyRoute.useParams();
        return <EditPartyPage partyId={Number(partyId)} />;
    },
});

const newOrgEmployeeRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/parties/$partyId/employees/new",
    component: function NewOrgEmployeeRoute() {
        const { partyId } = newOrgEmployeeRoute.useParams();
        return <NewOrgEmployeePage partyId={Number(partyId)} />;
    },
});

const orgEmployeeRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/parties/$partyId/employees/$employeeId",
    component: function OrgEmployeeRoute() {
        const { partyId, employeeId } = orgEmployeeRoute.useParams();
        return <OrgEmployeePage partyId={Number(partyId)} employeeId={Number(employeeId)} />;
    },
});

const applicationSorts: ApplicationSort[] = ["number", "date", "client", "product", "cost", "status"];

const applicationsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/applications",
    validateSearch: (s: Record<string, unknown>): ApplicationsFilter => ({
        number: text(s.number),
        client: text(s.client),
        product: id(s.product),
        stage: applicationStages.includes(s.stage as ApplicationStage) ? (s.stage as ApplicationStage) : undefined,
        sort: applicationSorts.includes(s.sort as ApplicationSort) ? (s.sort as ApplicationSort) : undefined,
        asc: s.asc === true || s.asc === "true" ? true : undefined,
        page: page(s.page),
        size: registerPageSize(s.size),
    }),
    component: ApplicationsPage,
});

const dealsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/deals",
    validateSearch: (s: Record<string, unknown>): DealsFilter => ({
        q: text(s.q),
        product: id(s.product),
        stalled: s.stalled === true || s.stalled === "true" ? true : undefined,
    }),
    component: DealsPage,
});

const newApplicationRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/applications/new",
    validateSearch: (s: Record<string, unknown>): { client?: number } => ({ client: id(s.client) }),
    component: NewApplicationPage,
});

const applicationRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/applications/$applicationId",
    component: function ApplicationRoute() {
        const { applicationId } = applicationRoute.useParams();
        return <ApplicationPage key={applicationId} applicationId={Number(applicationId)} />;
    },
});

const applicationItemRoute = createRoute({
    getParentRoute: () => applicationRoute,
    path: "items/$itemNumber",
});

const contractStatuses: ContractStatus[] = ["Signed", "Active", "Completed", "Terminated", "BoughtOut"];
const isoDate = (value: unknown) => (typeof value === "string" && /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : undefined);

const contractSorts: ContractSort[] = ["signedOn", "number", "client", "product", "status", "cost", "financed", "overdue"];
const operators = ["Equals", "Range", "In", "Contains"];
const characteristicFilters = (value: unknown): CharacteristicFilter[] | undefined => {
    let list = value;
    if (typeof value === "string") {
        try {
            list = JSON.parse(value) as unknown;
        } catch {
            return undefined;
        }
    }
    if (!Array.isArray(list)) return undefined;
    const valid = list.filter(
        (f): f is CharacteristicFilter => typeof f === "object" && f !== null && typeof (f as CharacteristicFilter).code === "string" && operators.includes((f as CharacteristicFilter).operator),
    );
    return valid.length ? valid : undefined;
};

const contractsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/contracts",
    validateSearch: (s: Record<string, unknown>): ContractSearch => ({
        q: text(s.q),
        product: id(s.product),
        status: contractStatuses.includes(s.status as ContractStatus) ? (s.status as ContractStatus) : undefined,
        from: isoDate(s.from),
        to: isoDate(s.to),
        chr: characteristicFilters(s.chr),
        overdue: s.overdue === true || s.overdue === "true" ? true : undefined,
        sort: contractSorts.includes(s.sort as ContractSort) ? (s.sort as ContractSort) : undefined,
        asc: s.asc === true || s.asc === "true" ? true : undefined,
        page: page(s.page),
        size: registerPageSize(s.size),
    }),
    component: ContractsPage,
});

const contractTabs: ContractTab[] = ["terms", "items", "schedule", "payments", "revisions", "documents", "letters", "history"];

const contractRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/contracts/$contractId",
    validateSearch: (s: Record<string, unknown>): { tab?: ContractTab } => ({
        tab: contractTabs.includes(s.tab as ContractTab) ? (s.tab as ContractTab) : undefined,
    }),
    component: function ContractRoute() {
        const { contractId } = contractRoute.useParams();
        return <ContractPage key={contractId} contractId={Number(contractId)} />;
    },
});

// CTR-6: the draft of a supplementary agreement, a page of its own.
const contractDraftRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/contracts/$contractId/draft",
    component: function ContractDraftRoute() {
        const { contractId } = contractDraftRoute.useParams();
        return <DraftPage key={contractId} contractId={Number(contractId)} />;
    },
});

const contractDraftItemRoute = createRoute({
    getParentRoute: () => contractDraftRoute,
    path: "items/$itemNumber",
});

const paymentStates: PaymentState[] = ["Unmatched", "AwaitingRate", "Allocated", "Partial", "Advance", "Reversed"];
const paymentSorts: PaymentSort[] = ["date", "amount", "payer", "contract"];

const paymentsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/payments",
    validateSearch: (s: Record<string, unknown>): PaymentsSearch => ({
        queue: s.queue === true || s.queue === "true" ? true : undefined,
        state: paymentStates.includes(s.state as PaymentState) ? (s.state as PaymentState) : undefined,
        from: isoDate(s.from),
        to: isoDate(s.to),
        currency: text(s.currency),
        q: text(s.q),
        sort: paymentSorts.includes(s.sort as PaymentSort) ? (s.sort as PaymentSort) : undefined,
        asc: s.asc === true || s.asc === "true" ? true : undefined,
        page: page(s.page),
        size: registerPageSize(s.size),
    }),
    component: PaymentsPage,
});

const overdueRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/payments/overdue",
    validateSearch: (search): { q?: string } => ({ q: text(search.q) }),
    component: () => {
        const { q } = overdueRoute.useSearch();
        return <OverduePage key={q ?? ""} initialQuery={q} />;
    },
});

const portfolioRoute = createRoute({ getParentRoute: () => rootRoute, path: "/payments/portfolio", component: PortfolioPage });

const leasingAssetsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/leasing-assets",
    component: AssetsPage,
});

const leasingAssetRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/leasing-assets/$contractId/$index",
    component: () => {
        const { contractId, index } = leasingAssetRoute.useParams();
        return <AssetPage key={`${contractId}/${index}`} contractId={Number(contractId)} index={Number(index)} />;
    },
});

const creditRoute = createRoute({ getParentRoute: () => rootRoute, path: "/credit", component: CreditPage });
const creditDossierRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/credit/applications/$applicationId",
    component: () => {
        const { applicationId } = creditDossierRoute.useParams();
        return <DossierPage key={applicationId} applicationId={Number(applicationId)} />;
    },
});

const flag = (value: unknown) => (value === true || value === "true" ? true : undefined);

/** Design S1: the tree, the unit's card and its tabs in one page; the search keeps the unit, the tab and the filters. */
const structureRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/structure",
    validateSearch: (s: Record<string, unknown>): StructureSearch => ({
        unit: id(s.unit),
        tab: s.tab === "payment" || s.tab === "history" ? s.tab : undefined,
        q: text(s.q),
        closed: flag(s.closed),
        own: flag(s.own),
        dismissed: flag(s.dismissed),
        page: page(s.page),
    }),
    component: StructurePage,
});

const hireRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/structure/hire",
    validateSearch: (s: Record<string, unknown>): { unit?: number } => ({ unit: id(s.unit) }),
    component: function HireRoute() {
        const { unit } = hireRoute.useSearch();
        return <HirePage unitId={unit} />;
    },
});

const employeeRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/structure/employees/$employeeId",
    component: function EmployeeRoute() {
        const { employeeId } = employeeRoute.useParams();
        return <EmployeePage key={employeeId} employeeId={Number(employeeId)} />;
    },
});

// The old addresses of the two pages «Структура» replaced, kept for bookmarks.
const orgUnitsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/admin/org-units",
    beforeLoad: ({ search }) => {
        throw redirect({ to: "/structure", search: { unit: id((search as Record<string, unknown>).unit) }, replace: true });
    },
});

const employeesRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/admin/employees",
    beforeLoad: () => {
        throw redirect({ to: "/structure", search: {}, replace: true });
    },
});

const oneOf = <T extends string>(values: readonly T[], value: unknown) => (values.includes(value as T) ? (value as T) : undefined);

const yesNo = (value: unknown) => (value === true || value === "true" ? true : value === false || value === "false" ? false : undefined);

const adminRoute = createRoute({ getParentRoute: () => rootRoute, path: "/admin", component: AdminHome });
const directoryRoute = createRoute({ getParentRoute: () => rootRoute, path: "/admin/directory", component: DirectoryPage });
const privacyPolicyRoute = createRoute({ getParentRoute: () => rootRoute, path: "/admin/privacy-policy", component: PrivacyPolicyPage });
const privacyRequestsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/admin/privacy-requests", component: PrivacyRequestsPage });
const securityRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/account/security",
    validateSearch: (s: Record<string, unknown>): { result?: "success" | "cancelled" | "error" } => ({
        result: oneOf(["success", "cancelled", "error"] as const, s.result),
    }),
    component: AccountSecurityPage,
});

const accountsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/admin/accounts",
    validateSearch: (s: Record<string, unknown>): AccountsSearch => ({
        kind: oneOf<AccountKind>(["Employee", "Partner"], s.kind),
        q: text(s.q),
        status: oneOf<AccountStatus>(["Active", "Blocked", "New"], s.status),
        linked: yesNo(s.linked),
        unit: id(s.unit),
        page: page(s.page),
        create: s.create === true || s.create === "true" ? true : undefined,
    }),
    component: AccountsPage,
});

const accountRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/admin/accounts/$subject",
    component: function AccountRoute() {
        const { subject } = accountRoute.useParams();
        return <AccountPage key={subject} />;
    },
});

const rolesRoute = createRoute({ getParentRoute: () => rootRoute, path: "/admin/roles", component: RolesPage });

const newRoleRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/admin/roles/new",
    validateSearch: (s: Record<string, unknown>): { from?: number } => ({ from: id(s.from) }),
    component: function NewRoleRoute() {
        const { from } = newRoleRoute.useSearch();
        return <RolePage key={`new-${from ?? ""}`} />;
    },
});

const roleRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/admin/roles/$roleId",
    component: function RoleRoute() {
        const { roleId } = roleRoute.useParams();
        return <RolePage key={roleId} />;
    },
});

const assignmentsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/admin/assignments",
    validateSearch: (s: Record<string, unknown>): AssignmentsSearch => ({
        tab: oneOf<AssignmentTab>(["Active", "Expiring", "Closed"], s.tab),
        q: text(s.q),
        role: id(s.role),
        unit: id(s.unit),
        basis: text(s.basis),
        page: page(s.page),
    }),
    component: AssignmentsPage,
});

const accessRequestsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/admin/access-requests",
    validateSearch: (s: Record<string, unknown>): RequestsSearch => ({ tab: oneOf(["Pending", "Decided", "Settings"] as const, s.tab) }),
    component: RequestsPage,
});

const auditRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/admin/audit",
    validateSearch: (s: Record<string, unknown>): AuditSearch => ({
        entity: text(s.entity),
        id: id(s.id),
        user: text(s.user),
        correlation: text(s.correlation),
        from: isoDate(s.from),
        to: isoDate(s.to),
        section: oneOf<AuditSection>(
            ["SignIn", "Accounts", "Roles", "Access", "Structure", "Parties", "Applications", "Contracts", "Payments", "Products", "Reference", "Informing", "Other"],
            s.section,
        ),
        action: oneOf<AuditAction>(["Added", "Modified", "Deleted", "Recorded"], s.action),
        q: text(s.q),
        page: page(s.page),
    }),
    component: AuditPage,
});

const letterStatuses: LetterStatus[] = ["Queued", "Sent", "Skipped", "Failed"];
const informingEvents: InformingEvent[] = ["ContractConcluded", "RevisionSigned", "ContractStatusChanged", "PaymentReceived", "AccountWentOverdue", "PaymentDue", "ContractEnds"];
const informingEvent = (v: unknown) => (informingEvents.includes(v as InformingEvent) ? (v as InformingEvent) : undefined);

const informingRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/informing",
    validateSearch: (s: Record<string, unknown>): OverviewSearch => ({ days: Number(s.days) === 7 ? 7 : Number(s.days) === 90 ? 90 : undefined }),
    component: OverviewPage,
});

const subscriptionsSearch = (s: Record<string, unknown>): SubscriptionsSearch => ({
    state: s.state === "on" || s.state === "off" ? s.state : undefined,
    event: informingEvent(s.event),
    mode: s.mode === "Urgent" || s.mode === "Batch" ? (s.mode as DeliveryMode) : undefined,
    product: id(s.product),
    q: text(s.q),
});

const subscriptionsRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/informing/subscriptions",
    validateSearch: subscriptionsSearch,
    component: () => <SubscriptionsPage />,
});

/** Design I2: a new subscription opens over the list; from a product's tab it is bound to the product. */
const newSubscriptionRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/informing/subscriptions/new",
    validateSearch: subscriptionsSearch,
    component: function NewSubscriptionRoute() {
        const { product } = newSubscriptionRoute.useSearch();
        return <SubscriptionsPage open={{ productId: product }} />;
    },
});

const subscriptionRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/informing/subscriptions/$subscriptionId",
    validateSearch: subscriptionsSearch,
    component: function SubscriptionRoute() {
        const { subscriptionId } = subscriptionRoute.useParams();
        return <SubscriptionsPage key={subscriptionId} open={{ id: Number(subscriptionId) }} />;
    },
});

const informingTemplatesRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/informing/templates",
    validateSearch: (s: Record<string, unknown>): TemplatesSearch => ({ q: text(s.q), used: s.used === true || s.used === "true" ? true : undefined }),
    component: InformingTemplatesPage,
});

const newInformingTemplateRoute = createRoute({ getParentRoute: () => rootRoute, path: "/informing/templates/new", component: () => <TemplatePage /> });

const informingTemplateRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/informing/templates/$templateId",
    component: function InformingTemplateRoute() {
        const { templateId } = informingTemplateRoute.useParams();
        return <TemplatePage key={templateId} templateId={Number(templateId)} />;
    },
});

const lettersRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/informing/letters",
    validateSearch: (s: Record<string, unknown>): LettersSearch => ({
        status: letterStatuses.includes(s.status as LetterStatus) ? (s.status as LetterStatus) : undefined,
        awaitingEmail: s.awaitingEmail === true || s.awaitingEmail === "true" ? true : undefined,
        subscription: id(s.subscription),
        event: informingEvent(s.event),
        q: text(s.q),
        page: page(s.page),
        from: isoDate(s.from),
        to: isoDate(s.to),
        letter: id(s.letter),
    }),
    component: LettersPage,
});

/** The old address of a letter: it opens in the journal's modal now (design I6). */
const letterRoute = createRoute({
    getParentRoute: () => rootRoute,
    path: "/informing/letters/$letterId",
    beforeLoad: ({ params }) => {
        throw redirect({ to: "/informing/letters", search: { letter: Number(params.letterId) } as never, replace: true });
    },
});

const informingSettingsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/informing/settings", component: InformingSettingsPage });

const routeTree = rootRoute.addChildren([
    indexRoute,
    nsiRoute,
    dictionariesRoute,
    dictionaryRoute,
    ratesRoute,
    calendarRoute,
    rateIndexesRoute,
    characteristicsRoute,
    newCharacteristicRoute,
    characteristicRoute,
    assetTypesRoute,
    assetTypeRoute,
    productsRoute,
    newProductRoute,
    productRoute,
    templatesRoute,
    partiesRoute,
    clientsRoute,
    newClientRoute,
    partnersRoute,
    newPartnerRoute,
    newPartyRoute,
    partyRoute,
    editPartyRoute,
    newOrgEmployeeRoute,
    orgEmployeeRoute,
    dealsRoute,
    applicationsRoute,
    newApplicationRoute,
    applicationRoute.addChildren([applicationItemRoute]),
    contractsRoute,
    contractRoute,
    contractDraftRoute.addChildren([contractDraftItemRoute]),
    paymentsRoute,
    overdueRoute,
    portfolioRoute,
    leasingAssetsRoute,
    leasingAssetRoute,
    creditRoute,
    creditDossierRoute,
    structureRoute,
    hireRoute,
    employeeRoute,
    orgUnitsRoute,
    employeesRoute,
    adminRoute,
    directoryRoute,
    privacyPolicyRoute,
    privacyRequestsRoute,
    securityRoute,
    accountsRoute,
    accountRoute,
    rolesRoute,
    newRoleRoute,
    roleRoute,
    assignmentsRoute,
    accessRequestsRoute,
    auditRoute,
    informingRoute,
    subscriptionsRoute,
    newSubscriptionRoute,
    subscriptionRoute,
    informingTemplatesRoute,
    newInformingTemplateRoute,
    informingTemplateRoute,
    lettersRoute,
    letterRoute,
    informingSettingsRoute,
]);

export function createAppRouter() {
    return createRouter({ routeTree, defaultPreload: false, scrollRestoration: true });
}

declare module "@tanstack/react-router" {
    interface Register {
        router: ReturnType<typeof createAppRouter>;
    }
}
