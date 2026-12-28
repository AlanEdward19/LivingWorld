#!/usr/bin/env bash
# Build da solution (Release). Uso: bash scripts/build.sh [unit|integration]
#   (padrão) tudo; com o nome, só aquele projeto de teste e o que ele usa (as partes do CI, #1329).
set -euo pipefail
cd "$(dirname "$0")/.."
[ -f LivingWorld.sln ] || { echo "LivingWorld.sln não existe — rode a Fase 0 do ROADMAP.md" >&2; exit 1; }
case "${1:-}" in
  "") TARGET=LivingWorld.sln;;
  unit) TARGET=tests/LivingWorld.Tests.Unit;;
  integration) TARGET=tests/LivingWorld.Tests.Integration;;
  *) echo "uso: build.sh [unit|integration]" >&2; exit 2;;
esac
dotnet build "$TARGET" -c Release --nologo -warnaserror
