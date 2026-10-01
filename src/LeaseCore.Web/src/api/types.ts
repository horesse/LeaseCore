// Shapes of the API answers (records in src/Modules/*/Endpoints). Enums come as strings, dates as yyyy-MM-dd.

export interface Me {
    subject: string | null;
    userName: string | null;
    partyId: string | null;
    roles: string[];
}

export interface CurrentEmployee {
    personnelNumber: string;
    fullName: string;
    shortName: string;
    position: string;
    unitName: string;
}

// Reference data (REF-1, REF-2, REF-3)

export interface Dictionary {
    id: number;
    code: string;
    name: string;
    description: string | null;
    isSystem: boolean;
    isHierarchical: boolean;
    isArchived: boolean;
}

/** Where a dictionary is used; a user dictionary nothing refers to can be deleted (вне ТЗ). */
export interface DictionaryUsage {
    entryCount: number;
    characteristics: { id: number; code: string; name: string; isArchived: boolean; isInUse: boolean; assetTypes: string[] }[];
    products: { productId: number; code: string; name: string; versions: number[] }[];
    canDelete: boolean;
}

export interface DictionaryEntry {
    id: number;
    code: string;
    name: string;
    sortOrder: number;
    parentId: number | null;
    validFrom: string;
    validTo: string | null;
    /** FRM-10: the row's coefficient for lookup(). */
    value: number | null;
}

export type RateSource = "Nbrb" | "Manual";

export interface ExchangeRate {
    currencyCode: string;
    date: string;
    rate: number;
    scale: number;
    source: RateSource;
}

// Catalog (CHR-1 … CHR-5)

export const characteristicTypes = [
    "String",
    "Integer",
    "Decimal",
    "Boolean",
    "Date",
    "Dictionary",
    "MultiDictionary",
    "Money",
] as const;

export type CharacteristicType = (typeof characteristicTypes)[number];

export interface CharacteristicRules {
    minLength?: number | null;
    maxLength?: number | null;
    pattern?: string | null;
    min?: number | null;
    max?: number | null;
    scale?: number | null;
    /** CHR-7: one open contract per value (VIN). */
    unique?: boolean;
}

export interface Characteristic {
    id: number;
    code: string;
    name: string;
    type: CharacteristicType;
    dictionaryCode: string | null;
    unit: string | null;
    hint: string | null;
    isSensitive: boolean;
    rules: CharacteristicRules;
    isInUse: boolean;
    isArchived: boolean;
}

export interface SaveCharacteristic {
    code: string;
    name: string;
    type: CharacteristicType;
    dictionaryCode: string | null;
    unit: string | null;
    hint: string | null;
    isSensitive: boolean;
    rules: CharacteristicRules;
}

export interface AssetType {
    id: number;
    code: string;
    name: string;
    parentId: number | null;
    publishedVersion: number | null;
    publishedVersionId: number | null;
    hasDraft: boolean;
}

export type SchemaStatus = "Draft" | "Published";

export interface SchemaItem {
    characteristicId: number;
    code: string;
    name: string;
    type: CharacteristicType;
    order: number;
    required: boolean;
    group: string | null;
    inherited: boolean;
    visibleWhen?: string | null;
    requiredWhen?: string | null;
    formula?: string | null;
    dependsOn?: string | null;
}

export interface SchemaVersion {
    id: number;
    assetTypeId: number;
    number: number;
    status: SchemaStatus;
    publishedAt: string | null;
    items: SchemaItem[];
}

// Products (PRD-1 … PRD-5, FRM-*)

export type ClientType = "Individual" | "Entrepreneur" | "Organization";
export type ScheduleType = "Annuity" | "Differentiated" | "Seasonal";
export type PricingKind = "Fixed" | "IndexMargin" | "Formula";
export type AllocationStrategy = "PenaltiesOverdueCurrent" | "ByPurpose";
export type FormSection = "Client" | "Items" | "Terms" | "Participants" | "Files" | "Extra";
export type ProductVersionStatus = "Draft" | "Published" | "Archived";
export type FormulaType = "Decimal" | "Boolean" | "String" | "Date";

export interface Pricing {
    kind: PricingKind;
    value: number;
    indexCode?: string | null;
    expression?: string | null;
}

export interface NumberRange {
    min: number;
    max: number;
}

export interface AmountLimit {
    currency: string;
    min: number;
    max: number;
}

export interface ProductTerms {
    assetTypeIds: number[];
    clientTypes: ClientType[];
    currencies: string[];
    termMonths: NumberRange;
    advancePercent: NumberRange;
    amounts: AmountLimit[];
    rate: Pricing;
    advance: Pricing;
    commission: Pricing;
    scheduleTypes: ScheduleType[];
    seasonalCoefficients: number[];
    buyoutPercent: number;
    vatPercent: number;
    exchangeRateMarkupPercent: number;
    allocationStrategy: AllocationStrategy;
    penaltyRatePerDay: number;
    /** PRD-7: percent of the financed amount. */
    agentFeePercent?: number;
    /** CTR-2: e.g. «{ПРОДУКТ}-{ГГГГ}-{СЧЁТЧИК:6}». */
    contractNumberMask: string;
}

export interface FormSectionSettings {
    section: FormSection;
    order: number;
    enabled: boolean;
    required: boolean;
}

export interface ExtraField {
    characteristicId: number;
    code: string;
    order: number;
    required: boolean;
    group: string | null;
}

export interface ApplicationForm {
    sections: FormSectionSettings[];
    extraFields: ExtraField[];
}

export interface EligibilityRule {
    code: string;
    name: string;
    condition: string | null;
    constraint: string;
    message: string;
}

export interface Formula {
    path: string;
    code: string;
    name: string;
    expression: string;
    resultType: FormulaType;
    scope: string;
}

export interface Product {
    id: number;
    code: string;
    name: string;
    activeVersion: number | null;
    activeVersionId: number | null;
    hasDraft: boolean;
    /** Start of the active version's period. */
    activeFrom?: string | null;
    draftVersion?: number | null;
    /** Terms of the active version, else of the latest one (register summary). */
    terms?: ProductTerms | null;
}

export interface ProductVersion {
    id: number;
    productId: number;
    number: number;
    status: ProductVersionStatus;
    validFrom: string | null;
    validTo: string | null;
    publishedAt: string | null;
    terms: ProductTerms;
    form: ApplicationForm;
    rules: EligibilityRule[];
    formulas: Formula[];
    problems: Record<string, string[]>;
}

export type VariableGroup = "Application" | "Item" | "Client" | "Product";

export interface Variable {
    name: string;
    type: FormulaType;
    description: string;
    /** Short name shown in place of the code. */
    label: string;
    group: VariableGroup;
    /** The screen and field the value comes from. */
    source: string;
    /** For a dictionary characteristic: the dictionary whose entry codes the formula compares. */
    dictionaryCode: string | null;
}

/** FRM-10: a reference table for lookup('code', key). */
export interface LookupTable {
    code: string;
    name: string;
    keys: string[];
    /** Coefficient by row key, valid today. */
    rows: Record<string, number>;
}

export interface VariableCatalog {
    variables: Variable[];
    functions: string[];
    tables: LookupTable[];
}

/** FRM-9: one input of a formula; the value is invariant text (numbers with a dot, dates yyyy-MM-dd). */
export interface FormulaTrace {
    name: string;
    value: string | null;
}

export interface SandboxResult {
    errors: string[];
    value: unknown;
    type: FormulaType | null;
    error: string | null;
    inputs: FormulaTrace[] | null;
}

// PRD-5 form schema: JSON Schema of the application plus UI metadata.

export interface FormField {
    key: string;
    title: string;
    widget: string;
    dictionaryCode?: string | null;
    unit?: string | null;
    hint?: string | null;
    group?: string | null;
    order?: number;
    required?: boolean;
    sensitive?: boolean;
    inherited?: boolean;
    /** CHR-6: shown or required by a condition; the form asks the server. */
    conditional?: boolean;
    /** CHR-8: computed by a formula, not typed. */
    computed?: boolean;
    /** CHR-6: code of the dictionary field whose entry is the parent of this one's (марка → модель). */
    dependsOn?: string | null;
    clientTypes?: string[];
    role?: string;
}

export interface FormSchemaSection {
    key: string;
    title: string;
    order: number;
    required: boolean;
    fields: FormField[];
}

export interface FormSchemaAssetType {
    id: number;
    code: string;
    name: string;
    schemaVersionId: number;
    definition: string;
    fields: FormField[];
}

export interface JsonSchema {
    type?: string;
    title?: string;
    description?: string;
    properties?: Record<string, JsonSchema>;
    required?: string[];
    items?: JsonSchema;
    enum?: unknown[];
    minimum?: number;
    maximum?: number;
    minLength?: number;
    maxLength?: number;
    minItems?: number;
    [key: string]: unknown;
}

export interface FormSchema {
    productId: number;
    productVersionId: number;
    product: { code: string; name: string; version: number };
    jsonSchema: JsonSchema;
    ui: { sections: FormSchemaSection[]; assetTypes: FormSchemaAssetType[] };
}

// Parties and org structure (ORG-*, PER-*)

export type PartyKind = "Individual" | "Entrepreneur" | "Organization";
export type PartyRoleKind = "Client" | "Partner" | "Employee";

export interface PartyRole {
    kind: PartyRoleKind;
    partnerKind: "Supplier" | "Agent" | null;
}

export interface PartyListItem {
    id: number;
    kind: PartyKind;
    displayName: string;
    unp: string | null;
    roles: PartyRole[];
    /** ORG-9: «***» without pii.read. */
    compliance: ComplianceStatus;
    ownerUnitId: number;
    /** The organization's head, for the register's second line. */
    headName: string | null;
    /** Signed contracts of the client (those with an account), as the viewer sees them. */
    contracts: number;
    overdueContracts: number;
}

/** The register's role tabs: how many parties each would show with the other filters. */
export interface PartyRoleCounts {
    all: number;
    clients: number;
    partners: number;
    employees: number;
}

export interface Paged<T> {
    items: T[];
    total: number;
    page: number;
    pageSize: number;
}

export interface Person {
    lastName: string;
    firstName: string;
    middleName: string | null;
    birthDate: string;
    documentType: string;
    documentNumber: string;
}

export interface Organization {
    name: string;
    legalForm: string;
    headName: string | null;
}

export interface Contact {
    kind: "Phone" | "Email";
    value: string;
    note: string | null;
}

export interface Address {
    kind: "Legal" | "Actual" | "Residence";
    countryCode: string;
    city: string;
    line: string;
    postalCode: string | null;
}

export interface BankAccount {
    iban: string;
    currencyCode: string;
    bankBic: string;
}

export interface Party {
    id: number;
    kind: PartyKind;
    displayName: string;
    unp: string | null;
    person: Person | null;
    organization: Organization | null;
    roles: PartyRole[];
    contacts: Contact[];
    addresses: Address[];
    bankAccounts: BankAccount[];
    compliance: ComplianceStatus;
    ownerUnitId: number;
}

/** PER-6: the compliance status of a client; a status of the party, not of an application. */
export type ComplianceStatus = "NotChecked" | "Approved" | "Rejected" | "ManualReview";

export interface ComplianceDecision {
    id: number;
    status: ComplianceStatus;
    comment: string | null;
    decidedAt: string;
    decidedByName: string | null;
}

export interface Compliance {
    status: ComplianceStatus;
    decisions: ComplianceDecision[];
}

export interface PartyVersion {
    validFrom: string;
    validTo: string;
    operation: string;
    changedBy: string | null;
    changedByName: string | null;
    displayName: string;
    changes: { path: string; oldValue: unknown; newValue: unknown }[];
}

export interface OrgUnit {
    id: number;
    parentId: number | null;
    code: string;
    name: string;
    path: string;
    validFrom: string;
    validTo: string | null;
    /** ORG-16: the unit has payment methods of its own; otherwise it inherits them. */
    ownPayment: boolean;
}

export interface Employee {
    id: number;
    partyId: number;
    fullName: string;
    personnelNumber: string;
    accountSubject: string;
    position: string;
    unitId: number;
    unitPath: string;
    hiredOn: string;
    dismissedOn: string | null;
}

// Applications (APP-*) and their files (CMN-2)

export type ApplicationStatus = "Draft" | "UnderReview" | "Approved" | "Rejected" | "Contracted" | "Withdrawn";
export type ParticipantRole = "Guarantor" | "CoLessee" | "Agent";
export type FileKind = "Pdf" | "Jpeg" | "Png" | "Docx" | "Xlsx";

export interface LeaseItem {
    assetTypeId?: number | null;
    schemaVersionId?: number | null;
    cost?: number | null;
    supplierId?: number | null;
    characteristics?: Record<string, unknown> | null;
}

export interface LeaseTerms {
    currency?: string | null;
    termMonths?: number | null;
    advancePercent?: number | null;
    scheduleType?: ScheduleType | null;
    paymentDay?: number | null;
}

export interface ApplicationDocument {
    client?: { partyId?: number | null } | null;
    items?: LeaseItem[] | null;
    terms?: LeaseTerms | null;
    participants?: { role?: ParticipantRole | null; partyId?: number | null }[] | null;
    files?: { fileId: number; name?: string | null }[] | null;
    extra?: Record<string, unknown> | null;
}

export interface ApplicationFile {
    id: number;
    name: string;
    kind: FileKind;
    size: number;
    /** ORG-10: for staff only; partners never see it. */
    internal: boolean;
    uploadedAt: string;
    uploadedByName: string | null;
}

export interface StatusChange {
    status: ApplicationStatus;
    at: string;
    by: string | null;
    byName: string | null;
    comment: string | null;
}

export interface Application {
    id: number;
    number: string;
    date: string;
    status: ApplicationStatus;
    version: number;
    productId: number;
    productName: string;
    productVersionId: number;
    productVersionNumber: number;
    document: ApplicationDocument;
    clientName: string | null;
    files: ApplicationFile[];
    history: StatusChange[];
    createdByName: string | null;
    createdAt: string;
    updatedAt: string;
    ownerUnitId: number;
    /** ORG-10: the partner that created it, the only partner that may edit it. */
    createdByPartnerId: number | null;
}

export interface ApplicationListItem {
    id: number;
    number: string;
    date: string;
    status: ApplicationStatus;
    productId: number;
    productName: string;
    productVersionNumber: number;
    clientId: number | null;
    clientName: string | null;
    totalCost: number | null;
    currency: string | null;
    ownerUnitId: number;
    updatedAt: string;
}

export interface EvaluatedFormula {
    code: string;
    expression: string | null;
    value: number | null;
    error: string | null;
    inputs?: FormulaTrace[] | null;
}

export interface ItemTerms {
    index: number;
    rate: EvaluatedFormula;
    minAdvance: EvaluatedFormula;
    commission: EvaluatedFormula;
}

export interface ApplicationCheck {
    errors: Record<string, string[]>;
    terms: ItemTerms[] | null;
    /** PRD-7 */
    agentFeePercent?: number;
}

/** FRM-6: the product's terms for an application: per item values and what breaks the product's conditions. */
export interface ProductTermsEvaluation {
    items: ItemTerms[];
    violations: { path: string; message: string; rule: string | null }[];
    agentFeePercent: number;
    isEligible: boolean;
}

/** FRM-6 input: the application terms a product is evaluated on. */
export interface ApplicationTermsInput {
    date: string;
    clientType: ClientType;
    currency: string;
    termMonths: number;
    advancePercent: number;
    scheduleType: ScheduleType;
    items: { assetTypeId: number; cost: number; characteristics: Record<string, unknown> | null }[];
    extra?: Record<string, unknown> | null;
}

/** PRD-6: one changed field between two product versions; values are JSON text. */
export interface VersionChange {
    path: string;
    before: string | null;
    after: string | null;
}

export type ScheduleLineKind = "Advance" | "Lease" | "Buyout";

/** SCH-2: one line of a payment schedule. */
export interface ScheduleLine {
    number: number;
    kind: ScheduleLineKind;
    date: string;
    plannedDate: string;
    principal: number;
    income: number;
    vat: number;
    total: number;
    balance: number;
}

export interface PaymentSchedule {
    currency: string;
    type: ScheduleType;
    cost: number;
    advance: number;
    financed: number;
    buyout: number;
    lines: ScheduleLine[];
    totals: { principal: number; income: number; vat: number; total: number };
    roundingAdjustment: number;
}

/** APP-6: the preliminary schedule of an application; nothing is stored. */
export interface SchedulePreview {
    startDate: string;
    schedule: PaymentSchedule;
    rates: number[];
    seasonalCoefficients: number[] | null;
    vatPercent: number;
    warnings: string[];
}

// Contracts (CTR-1, CTR-2, CTR-7). The snapshot is what the revision copied at signing (E4).

export type ContractStatus = "Signed" | "Active" | "Completed" | "Terminated" | "BoughtOut";

export interface ContractListItem {
    id: number;
    number: string;
    signedOn: string;
    status: ContractStatus;
    compliance: ComplianceStatus;
    productId: number;
    productName: string;
    clientId: number;
    clientName: string;
    applicationId: number;
    applicationNumber: string;
    currency: string;
    cost: number;
    financed: number;
    ownerUnitId: number;
}

export interface ContractStatusChange {
    status: ContractStatus;
    on: string;
    at: string;
    by: string | null;
    byName: string | null;
    comment: string | null;
}

/** CTR-3: the first contract and the kinds of supplementary agreement. */
export type RevisionKind = "Initial" | "Restructuring" | "Details" | "ItemReplacement" | "Participants" | "EarlyBuyout" | "Termination" | "RateChange";

/** CTR-4: signedOn is the date on the paper, signedAt when we learned of it, effectiveFrom may be in the past. */
export interface RevisionSummary {
    id: number;
    number: number;
    kind: RevisionKind;
    kindName: string;
    signedOn: string;
    signedAt: string;
    effectiveFrom: string;
    signedByName: string | null;
    basis: string | null;
}

/** CTR-6: the open draft of a supplementary agreement, as the contract card shows it. */
export interface DraftSummary {
    number: number;
    kind: RevisionKind;
    kindName: string;
    version: number;
    createdAt: string;
    createdByName: string | null;
}

/** CTR-3: groups of fields; a kind of agreement changes only its own. */
export type FieldGroup = "Revision" | "Terms" | "Items" | "Participants" | "Details";

/** CTR-6: one field changed between two states of a revision, with its Russian name. */
export interface FieldChange {
    path: string;
    group: FieldGroup;
    label: string;
    old: string | null;
    new: string | null;
    sensitive: boolean;
}

export interface DraftVersion {
    number: number;
    createdAt: string;
    createdByName: string | null;
    restoredFrom: number | null;
}

export interface Draft {
    id: number;
    number: number;
    kind: RevisionKind;
    kindName: string;
    editable: FieldGroup[];
    version: number;
    createdAt: string;
    createdByName: string | null;
    base: RevisionSummary;
    signedOn: string;
    effectiveFrom: string;
    basis: string | null;
    snapshot: RevisionSnapshot;
    schedule: PaymentSchedule;
    changes: FieldChange[];
    versions: DraftVersion[];
    problems: string[];
}

/** CTR-6: a save of the draft form; a part left out keeps what the latest version has. */
export interface DraftInput {
    signedOn: string;
    effectiveFrom: string;
    basis: string | null;
    terms?: {
        termMonths: number;
        scheduleType: ScheduleType;
        paymentDay: number;
        buyoutPercent: number;
        seasonalCoefficients: number[] | null;
        rates: number[];
        manualPrincipal?: { number: number; principal: number }[] | null;
    };
    items?: { index: number; values: Record<string, unknown> }[];
    participants?: { role: ParticipantRole; partyId: number }[];
    refreshClient?: boolean;
}

/** CTR-5: the contract on a date, as known now or on another date. */
export interface ContractAsOf {
    on: string;
    knownOn: string | null;
    revision: RevisionSummary | null;
    snapshot: RevisionSnapshot | null;
    schedule: PaymentSchedule | null;
}

export interface PartySnapshot {
    id: number;
    type: PartyKind;
    displayName: string;
    unp: string | null;
    person: Person | null;
    organization: Organization | null;
    addresses: { kind: string; countryCode: string; city: string; line: string; postalCode: string | null }[];
    bankAccounts: { iban: string; currencyCode: string; bankBic: string }[];
    contacts: { kind: string; value: string }[];
    compliance: ComplianceStatus;
}

export interface PartyCard {
    party: PartySnapshot;
    legalFormName: string | null;
    documentTypeName: string | null;
}

export interface CharacteristicValue {
    code: string;
    name: string;
    type: string;
    unit: string | null;
    dictionaryCode: string | null;
    value: unknown;
    display: string | null;
    sensitive?: boolean;
}

export interface ItemSnapshot {
    index: number;
    assetTypeId: number;
    assetTypeCode: string;
    assetTypeName: string;
    schemaVersionId: number;
    schemaVersion: number;
    cost: number;
    supplierId: number | null;
    characteristics: CharacteristicValue[];
    values: Record<string, unknown>;
    rate: EvaluatedFormula;
    minAdvance: EvaluatedFormula;
    commission: EvaluatedFormula;
}

export interface RevisionSnapshot {
    application: { id: number; number: string; date: string };
    product: { id: number; code: string; name: string; versionId: number; versionNumber: number; validFrom: string | null; validTo: string | null };
    client: PartyCard;
    participants: { role: ParticipantRole; roleName: string; card: PartyCard }[];
    suppliers: PartyCard[];
    items: ItemSnapshot[];
    terms: {
        currency: string;
        termMonths: number;
        advancePercent: number;
        scheduleType: ScheduleType;
        paymentDay: number;
        scheduleStart: string;
        vatPercent: number;
        buyoutPercent: number;
        seasonalCoefficients: number[] | null;
        exchangeRateMarkupPercent: number;
        allocationStrategy: AllocationStrategy;
        penaltyRatePerDay: number;
        agentFeePercent?: number;
        agentFee?: number | null;
        /** SCH-7: an individual schedule, the reimbursement of each payment set by hand. */
        manualPrincipal?: { number: number; principal: number }[] | null;
    };
    financed: number;
    extra: { code: string; value: unknown }[];
    files: { fileId: number; name: string }[];
    dictionaries: { dictionaryCode: string; code: string; name: string | null; onDate: string }[];
}

export interface Contract {
    id: number;
    number: string;
    signedOn: string;
    status: ContractStatus;
    version: number;
    compliance: ComplianceStatus;
    applicationId: number;
    applicationNumber: string;
    productId: number;
    productName: string;
    productVersionNumber: number;
    clientId: number;
    clientName: string;
    currency: string;
    cost: number;
    financed: number;
    termMonths: number;
    activatedOn: string | null;
    closedOn: string | null;
    history: ContractStatusChange[];
    revision: RevisionSummary;
    snapshot: RevisionSnapshot;
    schedule: PaymentSchedule;
    revisions: RevisionSummary[];
    draft: DraftSummary | null;
    concludedAt: string;
    concludedByName: string | null;
    ownerUnitId: number;
}

/** E4: what a party, dictionary or the product says today about what the revision copied. */
export interface ContractChange {
    path: string;
    label: string;
    then: string;
    now: string;
}

export interface ConclusionPreview {
    numberPattern: string;
    clientName: string | null;
    clientCompliance: ComplianceStatus | null;
    problems: string[];
}
