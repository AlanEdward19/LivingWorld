#!/usr/bin/env bash
# Uso: bash scripts/profile-city-travel.sh [free|hero] [ref] [rodadas]
set -euo pipefail
cd "$(dirname "$0")/.."
mode="${1:-hero}"
ref="${2:-origin/main}"
rounds="${3:-3}"
case "$mode" in
  free|hero) ;;
  *) echo 'perfil esperado: free ou hero' >&2; exit 2 ;;
esac
export LW_CITY_PROFILE="$mode"
export LW_CITY_TRACE_DIR="${LW_CITY_TRACE_DIR:-artifacts/city-travel-$mode-$(date +%Y%m%d-%H%M%S)}"
export LW_GODOT_LIMIT_S="${LW_GODOT_LIMIT_S:-$((360 + ${LW_CITY_SOAK_SECONDS:-0}))}"
mkdir -p "$LW_CITY_TRACE_DIR"
bash scripts/client-stress.sh --compare "$ref" --only city --rounds "$rounds"
python3 scripts/check-city-travel.py "$LW_CITY_TRACE_DIR" "$mode"
