#!/usr/bin/env bash
# #581: todo Python chamado por scripts/ lê/escreve texto em UTF-8 explícito (no Windows o padrão é cp1252 e quebra o .cs)
# e escreve com LF (newline="\n"), para os goldens não voltarem em CRLF. Uso: bash scripts/test-python-utf8.sh
set -uo pipefail
cd "$(dirname "$0")/.."
fails=0
FILES="$(ls scripts/*.sh scripts/*.py | grep -v test-python-utf8)"
# read_text()/write_text() sem encoding, ou open() de texto (sem "b" no modo) sem encoding.
bad="$(grep -nE 'read_text\(\)|write_text\([^)]*\)' $FILES | grep -v 'encoding=' || true)"
bad+="$(grep -nE '\bopen\(' $FILES | grep -vE 'encoding=|"rb"|"wb"|urlopen|os\.open' || true)"
if [ -n "$bad" ]; then echo "FAIL - texto sem encoding utf-8:"; printf '%s\n' "$bad"; fails=$((fails + 1)); else echo "ok   - todo open/read_text/write_text declara encoding"; fi
# Escrita de texto sempre com newline="\n" (ou '\n').
bad="$(grep -nE "open\(.*['\"]w['\"]" $FILES | grep -vF 'newline=' || true)"
if [ -n "$bad" ]; then echo "FAIL - escrita sem newline=\"\n\":"; printf '%s\n' "$bad"; fails=$((fails + 1)); else echo "ok   - toda escrita de texto mantém LF"; fi
if [ "$fails" = 0 ]; then echo "test-python-utf8: OK"; else echo "test-python-utf8: $fails falha(s)" >&2; fi
exit "$fails"
