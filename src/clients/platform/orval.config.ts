import { defineConfig } from "orval";

// The platform's API client (docs/web-api-client.md): generated from openapi.json, the platform's document as
// OpenApiDocumentTests keeps it. `pnpm api` regenerates; dev and build run it.
export default defineConfig({
    platform: {
        input: { target: "./openapi.json" },
        output: {
            target: "src/api/generated/endpoints.ts",
            mode: "tags-split",
            schemas: { path: "src/api/generated/model", type: "zod" },
            client: "react-query",
            httpClient: "fetch",
            clean: true,
            urlEncodeParameters: true,
            override: {
                mutator: { path: "src/api/client.ts", name: "apiFetch" },
                includeZodSchemaInArguments: true,
                fetch: { includeHttpResponseReturnType: false, runtimeValidation: true, arrayFormat: "repeat" },
                query: { signal: true, version: 5, shouldSplitQueryKey: true },
            },
        },
    },
});
