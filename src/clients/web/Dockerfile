FROM node:22-slim AS build
WORKDIR /app

COPY package.json pnpm-lock.yaml pnpm-workspace.yaml ./
COPY web/package.json web/
COPY keycloak-theme/package.json keycloak-theme/
RUN corepack enable && pnpm --filter leasecore-web install --frozen-lockfile

COPY web/ web/
RUN pnpm --filter leasecore-web build

FROM mcr.microsoft.com/dotnet/nightly/yarp:2.3-preview
WORKDIR /app
COPY --from=build /app/web/dist /app/wwwroot
ENTRYPOINT ["dotnet", "/app/yarp.dll"]
