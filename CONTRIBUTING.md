# Contributing to Living World

Thank you for helping. This guide explains how to contribute and what we look for in a pull request.

By taking part, you agree to follow our [Code of Conduct](CODE_OF_CONDUCT.md).

## Ways to contribute

- **Report a bug** or **suggest an improvement** with the [issue templates](https://github.com/AlanEdward19/LivingWorld/issues/new/choose).
- **Pick up an issue.** The ones labeled [`good first issue`](https://github.com/AlanEdward19/LivingWorld/labels/good%20first%20issue) are small and well scoped; [`help wanted`](https://github.com/AlanEdward19/LivingWorld/labels/help%20wanted) ones are larger. What comes after what is in the [ROADMAP](ROADMAP.md) and in each issue's "Blocked by" field.
- **Content as data:** periods, professions, objects and scenarios in `scenarios/`. None of it requires touching the engine.
- **Improve the documentation** in `docs/`.

Internal documentation (`docs/`, `rules/`, the roadmap) is written in Portuguese. Issues and pull requests are welcome in English or Portuguese.

Before starting an issue, check that it is free (no assignee and no open PR citing `#n`), then assign it to yourself.
For larger changes, open an issue first so we can agree on the approach before you invest your time.

## Setup

The engine and API are .NET 10 / C#; the client is Godot 4.7 (GDScript). The architecture is in [docs/adr/](docs/adr/).

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download) and have `bash` available (Git Bash on Windows).
2. Run the gate: `bash scripts/verify.sh` (docs, build, lint and fast tests). It must exit 0.
3. For the client, install [Godot 4.7](https://godotengine.org/) and run `bash scripts/client-test.sh`.

Always use the scripts in `scripts/` instead of putting `dotnet test` together by hand. Coding agents: read [AGENTS.md](AGENTS.md).

## Engine rules (what a reviewer will check)

- **Determinism.** Same seed + same ticks = same world. No unseeded `Random`, `DateTime.Now` or random GUID in the
  simulation; all randomness comes from the world's seeded RNG ([rules/simulation-determinism.md](rules/simulation-determinism.md)).
- **Cohesion.** A new system comes in connected: what it writes needs a real causal consumer, and turning it off has to
  change the hash ([rules/living-world-cohesion.md](rules/living-world-cohesion.md)).
- **The LLM only interprets.** The LLM proposes language; the engine validates and applies. It never writes to the world
  state ([rules/llm-boundary.md](rules/llm-boundary.md)).
- **Content is data.** Professions, resources, periods, forms of government: a catalog in the scenario, never a C# `enum`.
- **No performance regressions.** Measure before and after and record it in the PR: `bash scripts/compare-simulation-cost.sh`
  (engine, at most +3% CPU and +2% allocation per NPC-tick) and `bash scripts/client-stress.sh` (client, FPS with 500 NPCs).
- **Tests.** New behavior has a test; a fixed bug has a test that fails without the fix. Criteria follow
  [rules/eval-criteria.md](rules/eval-criteria.md): no magic numbers, and a control arm for causal effects.
- **Short docs.** Every `.md` in `docs/` and `rules/` stays within 100 lines (`bash scripts/check-docs.sh`).
- **Big decisions.** A new dependency, or a change to the architecture or to a public contract (route, DTO, scenario or
  snapshot format), needs an ADR in `docs/adr/` and a conversation in the issue before the code.

## Branches and pull requests

1. Fork the repository (or create a branch, if you have access) from `main`: `feat/…`, `fix/…`, `docs/…`, `chore/…`.
2. Changes come in through pull requests; keep each PR focused on one thing.
3. Before pushing, run `bash scripts/test-affected.sh` (only what your change reaches). The PR runs everything: it is ready when `gate`, `client` and `integration` are green, or when `bash scripts/verify.sh` exits 0 locally.
4. Fill in the PR template and link the issue (`Closes #123`).

### Commit messages

We use [Conventional Commits](https://www.conventionalcommits.org/): `feat:`, `fix:`, `docs:`, `refactor:`, `test:`,
`chore:`, `ci:`. When the work closes a roadmap phase, cite it: `feat(phase-24): ...`. Subject in the imperative.

### Never commit

Secrets, API keys, `.env`, real personal data, or large saved worlds. Do not edit an applied migration or generated code.

## Security issues

Do not open a public issue for vulnerabilities. See [SECURITY.md](SECURITY.md).

## License

All rights reserved ([LICENSE](LICENSE)). By contributing, you agree that your contribution is distributed under the
project's license.
