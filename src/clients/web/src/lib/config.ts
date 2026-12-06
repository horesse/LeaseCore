/** Runtime settings of the environment: the API answers /config.json (Vite and the YARP container proxy it there). */
export interface AppConfig {
    authority: string;
    clientId: string;
    version: string;
    winterThemeEnabled?: boolean;
}

export let appVersion = "";
export let winterThemeEnabled = false;

export async function loadConfig(): Promise<AppConfig> {
    const response = await fetch("/config.json", { cache: "no-store" });
    if (!response.ok) throw new Error(`config.json: ${response.status}`);
    const config = (await response.json()) as AppConfig;
    appVersion = config.version;
    winterThemeEnabled = config.winterThemeEnabled === true;
    return config;
}
