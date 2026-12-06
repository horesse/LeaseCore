import path from "node:path";
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";

// Under Aspire the API address comes from the service reference; standalone, the API's launch profile.
const api = process.env.services__api__http__0 ?? process.env.API_HTTP ?? "http://localhost:5080";

export default defineConfig({
    plugins: [react(), tailwindcss()],
    resolve: { alias: { "@": path.resolve(import.meta.dirname, "src") } },
    server: {
        // Fixed: the Keycloak realm allows redirects to this port only (localhost, demo.localhost, neman.localhost).
        port: 5173,
        strictPort: true,
        // xfwd: the API finds the company by the browser's host (neman.localhost:5173), passed in X-Forwarded-Host.
        // /config.json too: the API answers it with the Keycloak of the environment, the build carries none.
        proxy: {
            "/api": { target: api, changeOrigin: true, xfwd: true },
            "/config.json": { target: api, changeOrigin: true },
            "/privacy.html": { target: api, changeOrigin: true },
        },
    },
    build: {
        chunkSizeWarningLimit: 1500,
        rolldownOptions: {
            output: {
                codeSplitting: { groups: [{ name: "vendor", test: /[\\/]node_modules[\\/]/ }] },
            },
        },
    },
});
