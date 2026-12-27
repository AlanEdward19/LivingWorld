# Security Policy

## Supported versions

The project has no releases yet: security fixes go into the `main` branch. Update before reporting.

## Reporting a vulnerability

**Do not open a public issue.** Use GitHub's [private vulnerability reporting](https://github.com/AlanEdward19/LivingWorld/security/advisories/new)
or send an email to **alan-edward@outlook.com.br** with:

- a description of the problem and its impact,
- the steps to reproduce it,
- the commit and platform you tested on.

You will get a confirmation within 72 hours and an update on the fix within 14 days. We credit you in the history of the
fix, unless you prefer otherwise.

## Scope

Areas of most interest: authorization of the admin routes (`X-Admin-Token`, ADR-0015) and of the historical-truth scope;
validation at the boundary for scenarios, saved worlds and API input; the LLM boundary (LLM output can never write to the
world state, [rules/llm-boundary.md](rules/llm-boundary.md)); storage of LLM provider keys; and the real-time channels
(`/visual/ws`, `/visual/sse`).
