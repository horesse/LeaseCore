import { defineConfig } from "orval";

// The API client (docs/web-api-client.md): types, Zod schemas, fetch functions and TanStack Query hooks, generated from
// openapi.json, the API's document as OpenApiDocumentTests keeps it. `npm run api` regenerates; dev and build run it.
export default defineConfig({
    leasecore: {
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
