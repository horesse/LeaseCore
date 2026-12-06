import { readFileSync } from "node:fs";
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import { keycloakify } from "keycloakify/vite-plugin";

export default defineConfig({
    plugins: [
        react(),
        {
            name: "leasecore-privacy-notice",
            generateBundle() {
                this.emitFile({
                    type: "asset",
                    fileName: "privacy.html",
                    source: readFileSync(new URL("../web/public/privacy.html", import.meta.url)),
                });
            },
        },
        keycloakify({
            themeName: "leasecore",
            accountThemeImplementation: "none",
            // Keycloak 26 only: one jar with a fixed name that the AppHost and the tests mount.
            keycloakVersionTargets: {
                "22-to-25": false,
                "all-other-versions": "leasecore-keycloak-theme.jar"
            }
        })
    ]
});
