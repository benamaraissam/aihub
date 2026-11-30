# syntax=docker/dockerfile:1
# MCP Store API (.NET 10). Build context: ./backend
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props McpStore.sln ./
COPY src/McpStore.Domain/McpStore.Domain.csproj src/McpStore.Domain/
COPY src/McpStore.Application/McpStore.Application.csproj src/McpStore.Application/
COPY src/McpStore.Infrastructure/McpStore.Infrastructure.csproj src/McpStore.Infrastructure/
COPY src/McpStore.Api/McpStore.Api.csproj src/McpStore.Api/
RUN dotnet restore src/McpStore.Api/McpStore.Api.csproj
COPY src/ src/
RUN dotnet publish src/McpStore.Api/McpStore.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM ghcr.io/astral-sh/uv:0.11.12 AS uv
FROM node:24-trixie-slim AS node

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# git: marketplace repository + smart HTTP (git http-backend)
# nodejs/npm (npx) and uv/uvx: launchers for stdio servers hosted by the gateway
RUN apt-get update \
    && apt-get install -y --no-install-recommends git ca-certificates curl \
    && rm -rf /var/lib/apt/lists/*
COPY --from=uv /uv /uvx /usr/local/bin/
COPY --from=node /usr/local/bin/node /usr/local/bin/node
COPY --from=node /usr/local/lib/node_modules/npm /usr/local/lib/node_modules/npm
RUN ln -s ../lib/node_modules/npm/bin/npm-cli.js /usr/local/bin/npm \
    && ln -s ../lib/node_modules/npm/bin/npx-cli.js /usr/local/bin/npx \
    && node --version && npx --version && uvx --version && git --version
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true \
    Store__DataDirectory=/data \
    UV_CACHE_DIR=/data/.cache/uv \
    UV_PYTHON_INSTALL_DIR=/data/.cache/uv-python \
    npm_config_cache=/data/.cache/npm \
    HOME=/data
WORKDIR /app
COPY --from=build /app ./
RUN mkdir -p /data && chown -R app:app /data
USER app
VOLUME ["/data"]
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=5 \
    CMD curl -fsS http://127.0.0.1:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "McpStore.Api.dll"]
