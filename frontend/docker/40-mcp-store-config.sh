#!/bin/sh
# Writes the runtime SPA configuration from the environment (run by the nginx image's entrypoint).
#   API_BASE_URL=""                       → same origin, nginx proxies the API (default)
#   API_BASE_URL="http://127.0.0.1:5080"  → the SPA calls the API directly (CORS)
set -eu

target=/usr/share/nginx/html/assets/config.json
# JSON-escape backslashes and quotes, drop trailing slashes.
value=$(printf '%s' "${API_BASE_URL:-}" | sed -e 's/[\\"]/\\&/g' -e 's#/*$##')

if printf '{\n  "apiBaseUrl": "%s"\n}\n' "$value" > "$target" 2>/dev/null; then
  echo "$0: apiBaseUrl=\"$value\""
else
  echo "$0: cannot write $target, keeping the built-in configuration" >&2
fi
