#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="$DOTNET_ROOT:$PATH"

API_PORT="5190"
WEB_PORT="3190"
API_URL="http://127.0.0.1:${API_PORT}"
WEB_URL="http://127.0.0.1:${WEB_PORT}"
DATA_DIR="${SYSPULSE_DATA_DIR:-$ROOT_DIR/.local-data}"
DB_PATH="${SYSPULSE_DB_PATH:-$DATA_DIR/syspulse.db}"

mkdir -p "$DATA_DIR"

if [[ -z "${SYSPULSE_API_KEY:-}" ]]; then
  if command -v openssl >/dev/null 2>&1; then
    SYSPULSE_API_KEY="$(openssl rand -hex 24)"
  else
    SYSPULSE_API_KEY="$(od -An -N24 -tx1 /dev/urandom | tr -d ' \n')"
  fi
  export SYSPULSE_API_KEY
  echo "[syspulse] Generated ephemeral session SYSPULSE_API_KEY (not saved to disk)."
  echo "[syspulse] Use this key in the Alerts -> Rules tab if editing rules: ${SYSPULSE_API_KEY}"
fi

PIDS=()
cleanup() {
  echo ""
  echo "[syspulse] Shutting down services..."
  for pid in "${PIDS[@]:-}"; do
    if [[ -n "$pid" ]] && kill -0 "$pid" 2>/dev/null; then
      kill "$pid" 2>/dev/null || true
    fi
  done
  wait 2>/dev/null || true
}
trap cleanup EXIT INT TERM

AGENT_BIN="$ROOT_DIR/agent/syspulse-agent/target/release/syspulse-agent"
if [[ ! -x "$AGENT_BIN" ]]; then
  echo "[syspulse] Building Rust release agent..."
  cargo build --release --manifest-path "$ROOT_DIR/agent/syspulse-agent/Cargo.toml"
fi

echo "[syspulse] Starting .NET 9 API on ${API_URL}..."
ASPNETCORE_URLS="$API_URL" \
SYSPULSE_DB_PATH="$DB_PATH" \
SYSPULSE_CORS_ORIGINS="${WEB_URL},http://localhost:${WEB_PORT}" \
dotnet run --project "$ROOT_DIR/backend/src/SysPulse.Api/SysPulse.Api.csproj" -c Release --no-launch-profile &
PIDS+=("$!")

echo "[syspulse] Waiting for API /health..."
for _ in $(seq 1 40); do
  if curl -sf "${API_URL}/health" >/dev/null 2>&1; then
    break
  fi
  sleep 0.25
done

echo "[syspulse] Starting Rust collector agent -> ${API_URL}/api/v1/ingest..."
"$AGENT_BIN" --endpoint "${API_URL}/api/v1/ingest" --interval-ms 1000 &
PIDS+=("$!")

if [[ ! -d "$ROOT_DIR/web/node_modules" ]]; then
  echo "[syspulse] Installing web dependencies..."
  npm --prefix "$ROOT_DIR/web" install --no-audit --no-fund
fi

echo "[syspulse] Starting Next.js console on ${WEB_URL}..."
NEXT_PUBLIC_API_BASE_URL="$API_URL" \
npm --prefix "$ROOT_DIR/web" run dev &
PIDS+=("$!")

echo "[syspulse] Ready! Open ${WEB_URL} (Ctrl+C to stop all services)."
wait
