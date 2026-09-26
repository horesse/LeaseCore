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
        // Fixed: the Keycloak realm allows redirects to this origin only.
        port: 5173,
        strictPort: true,
        proxy: { "/api": { target: api, changeOrigin: true } }
    },
    // One bundle for an internal desktop back-office; code splitting buys nothing yet.
    build: { chunkSizeWarningLimit: 1500 }
});
