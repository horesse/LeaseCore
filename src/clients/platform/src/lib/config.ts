/** Runtime settings served next to the app (public/config.json in development, the static site elsewhere). */
export interface AppConfig {
    authority: string;
    clientId: string;
}

export async function loadConfig(): Promise<AppConfig> {
    const response = await fetch("/config.json", { cache: "no-store" });
    if (!response.ok) throw new Error(`config.json: ${response.status}`);
    return (await response.json()) as AppConfig;
}
