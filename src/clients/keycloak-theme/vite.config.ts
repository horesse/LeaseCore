import { readFileSync } from "node:fs";
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import { keycloakify } from "keycloakify/vite-plugin";

const buildProperties = readFileSync(new URL("../../../Directory.Build.props", import.meta.url), "utf8");
const versionPrefix = buildProperties.match(/<VersionPrefix>([^<]+)<\/VersionPrefix>/)?.[1];
const versionSuffix = buildProperties.match(/<VersionSuffix>([^<]+)<\/VersionSuffix>/)?.[1];
if (!versionPrefix) throw new Error("VersionPrefix is missing from Directory.Build.props");
const developmentVersion = [versionPrefix, versionSuffix].filter(Boolean).join("-");

export default defineConfig({
    plugins: [
        react(),
        {
            name: "leasecore-privacy-notice",
            generateBundle() {
                this.emitFile({
                    type: "asset",
                    fileName: "privacy.html",
                    source: readFileSync(new URL("../../LeaseCore.Api/Privacy/PrivacyPolicy.html", import.meta.url)),
                });
            },
        },
        keycloakify({
            themeName: "leasecore",
            accountThemeImplementation: "none",
            environmentVariables: [
                { name: "LEASECORE_APP_VERSION", default: developmentVersion },
                { name: "LEASECORE_SUPPORT_EMAIL", default: "" },
                { name: "LEASECORE_PRIVACY_URL", default: "" },
                { name: "LEASECORE_TEST_ENVIRONMENT", default: "false" },
            ],
            // Keycloak 26 only: one jar with a fixed name that the AppHost and the tests mount.
            keycloakVersionTargets: {
                "22-to-25": false,
                "all-other-versions": "leasecore-keycloak-theme.jar"
            }
        })
    ]
});
