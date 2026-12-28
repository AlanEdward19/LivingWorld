#!/usr/bin/env bash
# Veredito dos checks `gate`, `client` e `integration` (#1329): verde só se cada parte passou, ou foi pulada pelo que a mudança alcança.
# Uso: NEEDS='<toJSON(needs)>' bash scripts/ci-verdict.sh [job=escopos em que pode ser pulado, separados por vírgula]...
#   ex.: ci-verdict.sh checks= unit=docs    `checks` nunca pode ser pulado; `unit`, só num PR de textos
# Falha, cancelamento, parte pulada sem motivo, job que não veio ou escopo desconhecido: sai 1.
set -euo pipefail
python3 - "$@" <<'PY'
import json, os, sys
needs = json.loads(os.environ["NEEDS"])
scope = needs.get("scope", {}).get("outputs", {}).get("scope", "")
bad = []
if needs.get("scope", {}).get("result") != "success" or scope not in ("all", "client", "docs"):
    bad.append(f"scope: {needs.get('scope', {}).get('result', 'não veio')} ({scope or 'sem escopo'})")
rules = dict(arg.split("=", 1) for arg in sys.argv[1:])
if not rules:
    bad.append("nenhum job para conferir")
for job, allowed in rules.items():
    result = needs.get(job, {}).get("result", "não veio")
    if result == "success":
        print(f"ci-verdict: {job} passou")
    elif result == "skipped" and scope in allowed.split(",") and scope:
        print(f"ci-verdict: {job} pulado: a mudança é só '{scope}' e não o alcança")
    else:
        bad.append(f"{job}: {result}")
print(f"ci-verdict: escopo {scope or '?'}: " + ("REPROVOU: " + "; ".join(bad) if bad else "OK"))
raise SystemExit(1 if bad else 0)
PY
