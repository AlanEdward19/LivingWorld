#!/usr/bin/env bash
# Gera o site do projeto (GitHub Pages) em artifacts/site e confere links, imagens e o par de idiomas; sai 1 se algo falta.
# Uso: bash scripts/site.sh [--serve [porta]]   (--serve: abre em http://localhost:8087)
set -euo pipefail
cd "$(dirname "$0")/.."
PY=""
for c in python3 python; do "$c" -c 'import sys; sys.exit(sys.version_info < (3, 9))' >/dev/null 2>&1 && { PY="$c"; break; }; done
[ -n "$PY" ] || { echo "site: precisa do Python 3.9 ou mais novo" >&2; exit 1; }
"$PY" scripts/build-site.py
if [ "${1:-}" = "--serve" ]; then exec "$PY" -m http.server "${2:-8087}" --bind 127.0.0.1 --directory artifacts/site; fi
