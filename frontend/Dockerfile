# syntax=docker/dockerfile:1

# ── Build ────────────────────────────────────────────────────────────────────
# Node 24 ships npm 11, the version that produced package-lock.json (npm 10 rejects its optional peer entries).
FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY . .
RUN npm run build -- --configuration production \
 && printf '{\n  "apiBaseUrl": ""\n}\n' > dist/mcp-store-web/browser/assets/config.json

# ── Runtime ──────────────────────────────────────────────────────────────────
FROM nginx:alpine
# Written into assets/config.json at container start (docker/40-mcp-store-config.sh).
# Empty = same origin: the SPA calls /api, /mcp, ... on this host and nginx proxies them to http://api:8080.
ENV API_BASE_URL=""
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --chmod=0755 docker/40-mcp-store-config.sh /docker-entrypoint.d/40-mcp-store-config.sh
COPY --from=build /app/dist/mcp-store-web/browser /usr/share/nginx/html
EXPOSE 80
