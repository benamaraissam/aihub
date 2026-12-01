#!/bin/sh
# Writes the runtime SPA configuration (Agentic schema) from the environment (run by the nginx image's entrypoint).
#   API_URL="http://127.0.0.1:5080/api"   → the SPA calls the API directly (CORS)
#   API_URL="" / unset                    → "/api": same origin, nginx proxies the API (default)
#   API_BASE_URL="http://127.0.0.1:5080"  → legacy: origin without /api, used when API_URL is unset
#   PRODUCTION=true|false                 → "production" flag (default true)
set -eu

target=/usr/share/nginx/html/assets/config.json
# JSON-escape backslashes and quotes, drop trailing slashes.
escape() { printf '%s' "$1" | sed -e 's/[\\"]/\\&/g' -e 's#/*$##'; }

if [ -n "${API_URL:-}" ]; then
  value=$(escape "$API_URL")
else
  value="$(escape "${API_BASE_URL:-}")/api"
fi
case "${PRODUCTION:-true}" in true|1|yes) production=true ;; *) production=false ;; esac

if printf '{\n  "production": %s,\n  "apiUrl": "%s"\n}\n' "$production" "$value" > "$target" 2>/dev/null; then
  echo "$0: apiUrl=\"$value\" production=$production"
else
  echo "$0: cannot write $target, keeping the built-in configuration" >&2
fi
