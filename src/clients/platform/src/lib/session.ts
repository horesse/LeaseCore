import { useMeGet } from "@/api/generated/me/me";

/** Roles of the realm `platform` (docs/platform.md, «API и роли»). */
export const Roles = {
    Owner: "platform-owner",
    TenantManager: "tenant-manager",
    Support: "support-engineer",
    Finance: "finance",
} as const;

export const roleNames: Record<string, string> = {
    [Roles.Owner]: "Владелец платформы",
    [Roles.TenantManager]: "Менеджер арендаторов",
    [Roles.Support]: "Инженер поддержки",
    [Roles.Finance]: "Финансы",
};

/**
 * What the signed-in administrator may do, by the platform's policies: the buttons follow it, the platform enforces it.
 * <c>ManageTenants</c> creates, renames and changes the status; <c>Subscriptions</c> changes the plan and the functions;
 * <c>ManageClusters</c> registers the database clusters and moves companies between them.
 */
export function useSession() {
    const me = useMeGet({ query: { staleTime: Infinity } });
    const roles = new Set(me.data?.roles ?? []);
    const any = (...names: string[]) => names.some((n) => roles.has(n));
    return {
        me: me.data,
        isLoading: me.isLoading,
        error: me.error,
        manageTenants: any(Roles.Owner, Roles.TenantManager),
        provisioning: any(Roles.Owner, Roles.TenantManager, Roles.Support),
        subscriptions: any(Roles.Owner, Roles.TenantManager, Roles.Finance),
        managePlans: any(Roles.Owner, Roles.Finance),
        manageClusters: any(Roles.Owner, Roles.Support),
    };
}
