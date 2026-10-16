import type { Availability, ClusterTier, MoveStep, TenantStatus } from "@/api/generated/model";

/** Statuses of a company (M1 «Статусы»). */
export const statusNames: Record<TenantStatus, string> = {
    Provisioning: "Подготовка",
    Trial: "Пробный",
    Active: "Активен",
    Grace: "Льготный период",
    Suspended: "Приостановлен",
    Disabled: "Отключён",
    Deleted: "Удалён",
};

/** The action that moves a company to the status (W4 and the like). */
export const statusActions: Partial<Record<TenantStatus, string>> = {
    Active: "Активировать",
    Grace: "Дать льготный период",
    Suspended: "Приостановить",
    Disabled: "Отключить",
    Deleted: "Удалить",
};

/** What the company's staff get in the status, shown in the window that moves it there. */
export const statusEffects: Partial<Record<TenantStatus, string>> = {
    Active: "Подписка оплачена, всё работает в пределах тарифа.",
    Grace: "Срок оплаты прошёл: работа без ограничений, администраторы компании видят напоминание.",
    Suspended: "Сотрудники смогут войти и смотреть данные, но не смогут ничего менять. Письма и фоновые задачи остановятся.",
    Disabled: "Вход закроется. Данные хранятся 90 дней, компанию можно вернуть.",
    Deleted: "Компания пропадёт из LeaseCore, её адрес перестанет открываться. Запись останется в журнале.",
};

/** Statuses whose reason the company's staff read (X1, X3), so the window asks for it. */
export const statusNeedsReason = (status: TenantStatus) => status === "Suspended" || status === "Disabled";

export type StatusTone = "green" | "amber" | "red" | "blue" | "zinc";

export const statusTones: Record<TenantStatus, StatusTone> = {
    Provisioning: "blue",
    Trial: "blue",
    Active: "green",
    Grace: "amber",
    Suspended: "red",
    Disabled: "zinc",
    Deleted: "zinc",
};

export const availabilityNames: Record<Availability, string> = {
    Included: "Входит",
    AddOn: "Докупка",
    None: "Недоступна",
};

/** Why a company has a function or not (T3 «Функции»). */
export const featureSources: Record<string, string> = {
    plan: "В тарифе",
    addon: "Докуплена",
    grant: "Выдана исключением",
    revoke: "Отключена исключением",
    none: "Не подключена",
};

/** The journal's actions (O4) in words. */
export const journalActions: Record<string, string> = {
    "tenant.created": "Создал арендатора",
    "tenant.renamed": "Переименовал",
    "tenant.status": "Сменил статус",
    "tenant.plan": "Сменил тариф",
    "tenant.feature": "Изменил функции",
    "tenant.provisioning": "Подготовка",
    "tenant.provisioning.failed": "Ошибка подготовки",
    "tenant.provisioning.retry": "Повторил подготовку",
    "tenant.seeded": "Добавлен со стенда",
    "plan.changed": "Изменил тариф",
    "cluster.created": "Добавил кластер",
    "cluster.changed": "Изменил кластер",
    "tenant.move": "Перенос между кластерами",
    "tenant.move.failed": "Ошибка переноса",
    "tenant.move.retry": "Повторил шаг переноса",
    "tenant.move.cancelled": "Отменил перенос",
};

export const journalAction = (code: string) => journalActions[code] ?? code;

/** «Платформа» for the platform's own steps, the login otherwise. */
export const actorName = (actor: string) => (actor === "platform" ? "Платформа" : actor);

/** What happens over a quota (B2, M1 «Что тарифицируется»). */
export const quotaKindNames: Record<string, string> = {
    hard: "Жёсткий",
    soft: "Мягкий +10%",
    overage: "Перерасход",
    rate: "Ограничение скорости",
};

export const quotaKindHints: Record<string, string> = {
    hard: "блокирует создание",
    soft: "ещё 10% сверх лимита, затем блок",
    overage: "работает дальше, сверх лимита в счёт",
    rate: "запросы сверх лимита ждут следующих суток",
};

/** The unit an overage is priced in. */
export const quotaUnits: Record<string, string> = {
    storage: "ГБ",
    database: "ГБ",
    emails: "письмо",
    prints: "документ",
    users: "пользователь",
    "portal-accounts": "учётка",
    "active-contracts": "договор",
    "api-calls": "запрос",
};

/** Invoice states. */
export const invoiceStatusNames: Record<string, string> = {
    Issued: "Выставлен",
    Paid: "Оплачен",
    Void: "Аннулирован",
};

/** Tiers of a database cluster (C1). */
export const clusterTierNames: Record<ClusterTier, string> = {
    Shared: "Общий кластер",
    Dedicated: "Выделенный кластер",
    TenantServer: "Сервер арендатора",
};

/** The tier filter of C1, in the plural. */
export const clusterTierFilters: Record<ClusterTier, string> = {
    Shared: "Общие",
    Dedicated: "Выделенные",
    TenantServer: "Серверы арендаторов",
};

/**
 * The six steps of a move between clusters as the admin reads them (W3, docs/operations.md «Перенос между
 * кластерами»), with the saga's step each belongs to: the read-only window and the switch are one step of the saga.
 */
export const moveSteps: { title: string; step: MoveStep }[] = [
    { title: "База на новом кластере", step: "Database" },
    { title: "Схема от LeaseCore", step: "Schema" },
    { title: "Копирование логической репликацией", step: "Copy" },
    { title: "Короткое окно только для чтения, догнать изменения", step: "Switch" },
    { title: "Переключить каталог, процессы LeaseCore перезапускаются", step: "Switch" },
    { title: "Старая база остаётся только для чтения", step: "Done" },
];

const moveOrder: MoveStep[] = ["Database", "Schema", "Copy", "Switch", "Done"];

/** Where a step of {@link moveSteps} is while the move is at <c>current</c>. */
export function moveStepState(step: MoveStep, current: MoveStep): "done" | "current" | "waiting" {
    if (current === "Done") return "done";
    const at = moveOrder.indexOf(current);
    const index = moveOrder.indexOf(step);
    return index < at ? "done" : index === at ? "current" : "waiting";
}
