#!/usr/bin/env bash
#
# LinkBalaa setup wizard.
#
#   ./setup.sh            interactive
#   ./setup.sh local      run with dotnet
#   ./setup.sh docker     run in a container
#
# Non-interactive use: set PORT, BIND_ALL, WHITELIST_URL, IMAGE_NAME,
# CONTAINER_NAME, VOLUME_NAME in the environment.

set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT"

if [ -t 1 ]; then
    BOLD=$'\033[1m'
    DIM=$'\033[2m'
    GREEN=$'\033[32m'
    RED=$'\033[31m'
    YELLOW=$'\033[33m'
    RESET=$'\033[0m'
else
    BOLD='' DIM='' GREEN='' RED='' YELLOW='' RESET=''
fi

say() { printf '%s\n' "$*"; }
ok() { printf '%s%s%s\n' "$GREEN" "$*" "$RESET"; }
warn() { printf '%s%s%s\n' "$YELLOW" "$*" "$RESET"; }
die() {
    printf '%s%s%s\n' "$RED" "$*" "$RESET" >&2
    exit 1
}

usage() {
    cat <<'EOF'
LinkBalaa setup

  ./setup.sh            interactive wizard
  ./setup.sh local      run locally with dotnet
  ./setup.sh docker     build and run in Docker

Environment overrides:
  PORT             port to listen on        (local 5142, docker 8080)
  BIND_ALL         "y" to bind 0.0.0.0      (default: loopback only)
  WHITELIST_URL    optional https URL pulled every 24h
  IMAGE_NAME       docker image name        (default: linkbalaa)
  CONTAINER_NAME   docker container name    (default: linkbalaa)
  VOLUME_NAME      docker volume for the DB (default: linkbalaa-data)
EOF
}

ask() {
    local prompt="$1" default="${2-}" reply=""
    if [ -t 0 ]; then
        if [ -n "$default" ]; then
            read -r -p "$prompt [$default]: " reply || true
        else
            read -r -p "$prompt: " reply || true
        fi
    fi
    REPLY="${reply:-$default}"
}

confirm() {
    local prompt="$1" default="${2:-n}" reply=""
    if [ -t 0 ]; then
        read -r -p "$prompt " reply || true
    fi
    reply="${reply:-$default}"
    case "$reply" in
        y | Y | yes | YES) return 0 ;;
        *) return 1 ;;
    esac
}

[ -f "$ROOT/src/LinkBalaa.Web/LinkBalaa.Web.csproj" ] ||
    die "Run this from the LinkBalaa repository root (csproj not found)."
[ -f "$ROOT/src/LinkBalaa.Web/wwwroot/whitelist.txt" ] ||
    warn "No wwwroot/whitelist.txt found. The checker will report everything as unsafe."

case "${1:-}" in
    -h | --help)
        usage
        exit 0
        ;;
esac

MODE="${1:-${MODE:-}}"

say ""
say "${BOLD}LinkBalaa setup${RESET}"
say "${DIM}Follow a link to its destination, then check the domain against the list.${RESET}"
say ""

case "$MODE" in
    local | dotnet) MODE=local ;;
    docker) MODE=docker ;;
    "")
        say "How do you want to run it?"
        say "  1) Locally with dotnet  — HTTP on this machine"
        say "  2) Docker               — container plus a volume for the database"
        say ""
        ask "Choose" "1"
        case "$REPLY" in
            1 | local) MODE=local ;;
            2 | docker) MODE=docker ;;
            *) die "Unknown choice: $REPLY" ;;
        esac
        ;;
    *)
        die "Unknown mode '$MODE'. Use: ./setup.sh [local|docker]"
        ;;
esac

if [ "$MODE" = local ]; then
    default_port="${PORT:-5142}"
else
    default_port="${PORT:-8080}"
fi

ask "Port" "$default_port"
PORT="$REPLY"
[[ "$PORT" =~ ^[0-9]+$ ]] || die "Port must be a number."

if [ "${BIND_ALL:-n}" = "y" ] || confirm "Reachable from other machines (bind 0.0.0.0)? (y/N)" "n"; then
    BIND="0.0.0.0"
else
    BIND="127.0.0.1"
fi

say ""
say "${DIM}Optional: the server can pull the whitelist from a URL every 24 hours."
say "Leave blank to use only the bundled wwwroot/whitelist.txt.${RESET}"
ask "Whitelist URL" "${WHITELIST_URL:-}"
WHITELIST="$REPLY"

if [ -n "$WHITELIST" ] && ! printf '%s' "$WHITELIST" | grep -Eq '^https?://'; then
    die "Whitelist URL must start with http:// or https://."
fi

say ""
say "${BOLD}Summary${RESET}"
say "  Mode:      $MODE"
say "  URL:       http://${BIND}:${PORT}"
say "  Whitelist: ${WHITELIST:-bundled wwwroot/whitelist.txt (offline)}"
say ""

if [ "$MODE" = local ]; then
    command -v dotnet >/dev/null 2>&1 ||
        die "dotnet is not installed. Get the .NET 10 SDK: https://dotnet.microsoft.com/download"

    if ! dotnet --list-sdks 2>/dev/null | awk '{print $1}' | grep -q '^10\.'; then
        warn "No .NET 10 SDK found (dotnet --version: $(dotnet --version 2>/dev/null || echo unknown))."
        confirm "Continue anyway? (y/N)" "n" || die "Install the .NET 10 SDK and rerun."
    fi

    if [ "$BIND" = "0.0.0.0" ]; then
        warn "Binding to all interfaces: anyone who can reach this machine can use the checker."
    fi

    export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"
    if [ -n "$WHITELIST" ]; then
        export LinkBalaa__WhitelistUrl="$WHITELIST"
    fi

    ok "Starting LinkBalaa. Ctrl+C to stop."
    say ""
    exec dotnet run --project "$ROOT/src/LinkBalaa.Web" --urls "http://${BIND}:${PORT}"
fi

# Docker path.
command -v docker >/dev/null 2>&1 ||
    die "Docker is not installed: https://docs.docker.com/get-docker/"
docker info >/dev/null 2>&1 ||
    die "The Docker daemon is not running. Start Docker and rerun."

IMAGE_NAME="${IMAGE_NAME:-linkbalaa}"
CONTAINER_NAME="${CONTAINER_NAME:-linkbalaa}"
VOLUME_NAME="${VOLUME_NAME:-linkbalaa-data}"

say "Building image ${IMAGE_NAME} (the first build downloads the .NET images)..."
docker build -t "$IMAGE_NAME" "$ROOT"

if docker ps -a --format '{{.Names}}' | grep -qx "$CONTAINER_NAME"; then
    warn "Replacing existing container ${CONTAINER_NAME}."
    docker rm -f "$CONTAINER_NAME" >/dev/null
fi

docker_args=(
    --rm
    --name "$CONTAINER_NAME"
    -p "${BIND}:${PORT}:8080"
    -v "${VOLUME_NAME}:/app/data"
)

if [ -n "$WHITELIST" ]; then
    docker_args+=(-e "LinkBalaa__WhitelistUrl=${WHITELIST}")
fi

say ""
say "  Database volume: ${VOLUME_NAME} -> /app/data"
ok "Starting container. Ctrl+C to stop."
say ""
exec docker run "${docker_args[@]}" "$IMAGE_NAME"
