# scripts/ — comandos repetíveis executáveis

O agente **roda o script**, não monta o comando. Economiza token, padroniza flags e
dá saída 0/1 estável para os eval gates.

| Script | Faz | Flags |
|---|---|---|
| `test.sh` | `dotnet test` Release, Unit sem `Category=Scenario` (~2 min em 4 núcleos); `--fast` tira também os `Speed=Slow` (~1 min, laço do dia a dia) | `--fast`, `--watch`, `--filter <padrão>`, `--scenarios`, `--all`, `--project integration\|longrunning`, `--heavy`, `--no-build` |
| `lint.sh` | `dotnet format` (whitespace + style) só nos `.cs` mudados desde a base da branch (`LW_LINT_BASE`, padrão `origin/feat/gameplay-aaa`); em CI ou sem base, a solution inteira | `--full` (solution inteira), `--fix` (aplica) |
| `build.sh` | `dotnet build -c Release -warnaserror` (sem web) | — |
| `check-docs.sh` | Falha se algum `.md` passar de 100 linhas | — |
| `find-godot.sh`, `test-find-godot.sh` | Acha o Godot (GODOT_BIN, instalações padrão, PATH, Downloads) em Windows, macOS e Linux e texto do lançador de cada plataforma (#433); o teste usa pastas falsas e entra no verify.sh | — |
| `godot-dev.sh`, `test-isolated-user.sh` | Godot do projeto com `user://` isolado (#587, AD-397): capturas `--steps`, `client-test.sh` e `client-stress.sh` nunca gravam na pasta do jogador (preferências, progresso, logs, cache de shaders). Preferências da execução em `LW_USER_DIR` (sem ela, pasta temporária apagada no fim). O teste roda um `--steps` que muda o volume e entra num mundo (Godot puro e pelo wrapper) e confere por hash e data que a pasta do jogador não mudou; entra no `client-test.sh` | argumentos do Godot |
| `close-issues-from-pr.sh` | Fecha as issues citadas (`Closes #N, #M`) no corpo de um PR; o workflow `close-issues.yml` o chama ao mergear em `main` (o GitHub não fecha sozinho listas como `Closes #1, #2`) | `--list` (só imprime os números) |
| `client-stress.sh`, `test-client-stress.sh` | FPS do cliente na cena real (#457, #528): `stress:500`, casa aberta e a vista da cidade sem vsync da Vila (150) e da Cidade (400) do menu, numa API própria; média, p1/p5, pior quadro e draw calls; `--compare [ref]` alterna N pares com worktree temporário da ref e reprova regressão na média (3%) ou no p1 (5%); piso AAA que reprova (Cidade 90/p1 50, Vila 60/60); o teste confere veredito e piso em amostras fixas e entra no verify.sh | `[--compare [ref]] [--rounds N] [--tol PCT] [--p1-tol PCT] [--only a,b] [--no-house] [caminho-do-cliente]` |
| `package.sh`, `test-package.sh` | Zip do jogo por plataforma (#432, ADR-0066): cliente Godot exportado em release + API self-contained em `server/<rid>/` + LICENSE, em `artifacts/package/`; precisa dos export templates do Godot (`LW_PACKAGE_RUNTIME=<godot>` testa sem eles, nunca para distribuir). O workflow `release.yml` publica os zips numa tag `v*`; o teste confere o layout contra o `local_server.gd` e entra no verify.sh | `<windows\|macos\|linux> [--version vX.Y.Z]` |
| `make-icon.sh` | Ícone do jogo (#510): `client/godot/icon/icon.ico` (16–256 px) e `icon.icns` (16–1024 px) dos SVGs `icon.svg` e `icon_small.svg` (≤32 px), pelo próprio Godot, sem ferramenta externa; rode ao mudar um SVG e versione os gerados (`tests/test_app_icon.gd` falha se ficarem velhos; `test-package.sh` confere os caminhos dos presets) | `[--preview <pasta>]` (PNG por tamanho) |
| `compare-simulation-cost.sh` | Três pares alternados do MeasureHarness; tetos +3% CPU / +2% alocação | `<checkout-base> [saída]`; env `LW_AFTER_ENV` (só no braço novo), `LW_MEASURE_POP`, `LW_MEASURE_SCALE_ONLY=1`, `LW_MEASURE_BRAIN=1` |
| `compare-creation-cost.sh` | Mede 6.000 NPCs em três pares de processos alternados; falha acima de +5% | `<checkout-base> [saída]` |
| `profile.sh` | Perfil por sistema do tick (#158): tempo e bytes por sistema, despertares sem efeito e causa de cada agendamento; não é gate | `[--pop N] [--ticks N]` |
| `demography-report.sh` | Demografia de época (AD-130): N seeds × A anos de `ScenarioRunner.Create`; natalidade, mortalidade, 1q0, e0, TFR, intervalo entre partos, razão de sexo e nascimentos por mês; não é gate | `[seed-inicial] [seeds] [anos] [aquecimento]` |
| `paired-loneliness.py` | Solidão por pessoa (#489, AD-358), dois braços pareados por semente: linhas `solidao` do `demography-report` e do `MenuWorldsYearsReport` (`LW_MENU_LONELY=1`); por grupo (mora só, acompanhado) média ponderada, sementes maior/menor e intervalo de 90% da diferença; não é gate | `A.txt[,A2] B.txt[,B2] [--boot N]` |
| `llm-benchmark.sh`, `test-llm-benchmark.sh` | Benchmark da conversa pela conta Claude **do jogador** (#60): conversas sintéticas fixas pelo funil do jogo; latência p50/p95, taxa de reserva e de rejeitadas, tokens. Fora do gate: quem roda é o jogador, com o login dele; o teste usa um servidor falso local (`fake-anthropic.py`, sem rede nem credencial) e entra no verify.sh | `[--base-url URL] [--model ID] [--rounds N] [--json saída] [--no-build]` |
| `civ-report.sh` | Observatório de civilização (#112): N seeds × X anos em paralelo, sem persistência, série anual em JSON (`docs/domain/civilization-observatory.md`) | `[cenário] [seed-inicial] [seeds] [anos] [saída]` |
| `refresh-world-hashes.sh` | Regrava explicitamente goldens e pins após mudança de comportamento registrada em AD/ADR | — |
| `verify.sh` | **Gate**: check-docs + build (uma vez) + lint da branch e Unit do gate em paralelo; `--full` roda Unit, Integration e LongRunning em paralelo (logs por suíte) e os testes `Category=Timing` (tempo de relógio) sozinhos no fim | `--full`, `--nightly` (+ Heavy) |

Rode via `bash scripts/<x>.sh` (Git Bash no Windows).
Cenários pesados ficam fora do gate: `bash scripts/test.sh --scenarios` (Unit) ou `--project longrunning`.
Teste novo que passe de ~5 s ganha `[Trait("Category", "Scenario")]`; o que fica no gate e passa de ~2 s ganha
`[Trait("Speed", "Slow")]` (começa primeiro e sai do `--fast`; tempos em `docs/harness-speed.md`).
`--project longrunning` (100 anos, golden hashes, escala): ~12 min, ver STATE.md para as falhas conhecidas.

Comando novo que você repetiria → vira script aqui.
