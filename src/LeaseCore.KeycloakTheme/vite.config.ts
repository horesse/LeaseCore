import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import { keycloakify } from "keycloakify/vite-plugin";

export default defineConfig({
    plugins: [
        react(),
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
