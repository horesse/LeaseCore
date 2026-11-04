/** Runtime settings of the environment: the platform answers /config.json (Vite and the YARP container proxy it there). */
export interface AppConfig {
    authority: string;
    clientId: string;
}

export async function loadConfig(): Promise<AppConfig> {
    const response = await fetch("/config.json", { cache: "no-store" });
    if (!response.ok) throw new Error(`config.json: ${response.status}`);
    return (await response.json()) as AppConfig;
}
