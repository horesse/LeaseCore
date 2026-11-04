import path from "node:path";
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";

// Under Aspire the platform's address comes from the service reference; standalone, its launch profile.
const api = process.env.services__platform__http__0 ?? process.env.PLATFORM_HTTP ?? "http://localhost:5100";

export default defineConfig({
    plugins: [react(), tailwindcss()],
    resolve: { alias: { "@": path.resolve(import.meta.dirname, "src") } },
    server: {
        // Fixed: the realm platform allows redirects to this port only (client platform-web).
        port: 5174,
        strictPort: true,
        // /config.json too: the platform answers it with the Keycloak of the environment, the build carries none.
        proxy: {
            "/api": { target: api, changeOrigin: true },
            "/config.json": { target: api, changeOrigin: true },
        },
    },
    build: { chunkSizeWarningLimit: 1500 },
});
