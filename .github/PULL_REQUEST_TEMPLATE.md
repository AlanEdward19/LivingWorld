## What and why

<!-- What changes, and why? Link the issue: "Closes #123". -->

## How to test

<!-- Steps a reviewer can follow (scenario, seed, command). -->

## Performance

<!-- Engine: `bash scripts/compare-simulation-cost.sh` before/after. Client: `bash scripts/client-stress.sh`. Or "not applicable". -->

## Checklist

- [ ] `gate`, `client` and `integration` are green on this PR, or `bash scripts/verify.sh` exits 0 locally (and `bash scripts/client-test.sh`, if you touched `client/godot/`)
- [ ] New or updated tests for the changed behavior
- [ ] Determinism preserved (no `Random`/`DateTime.Now`/GUID in the simulation); goldens re-recorded only on purpose, with an AD/ADR
- [ ] A new system has a real causal consumer (`rules/living-world-cohesion.md`)
- [ ] Docs updated, if needed (`.md` ≤ 100 lines)
- [ ] No secrets or real personal data
