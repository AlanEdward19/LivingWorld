# docs/harness-controls.md — controles do harness por categoria

> Seção 3 do [HARNESS.md](../HARNESS.md) (índice), separada para o manifesto ficar dentro do teto de 100 linhas.
> Atualize aqui ao criar ou mudar um controle; o índice só aponta.

### Manutenibilidade
| Controle | Direção | Execução | Onde roda | Sinal p/ LLM? |
|---|---|---|---|---|
| `scripts/lint.sh` (`dotnet format`; no gate de rotina só os `.cs` mudados, `--full` na CI) | sensor | computacional | `verify.sh` | sim |
| `scripts/check-docs.sh` (teto 100 linhas/.md) | sensor | computacional | `verify.sh` | sim |
| `scripts/build.sh` (`-warnaserror`, `Nullable`) | sensor | computacional | `verify.sh` | sim |
| `rules/implementation.md` (unidade = 1 comportamento) | guia | inferencial | antes da tarefa | — |
| `.specs/LESSONS.md` (lição confirmada) | guia | inferencial | Specify/Design | — |

### Fitness de arquitetura
| Controle | Direção | Execução | Onde roda | Sinal p/ LLM? |
|---|---|---|---|---|
| `BannedApiAnalyzerTests.cs` + `BannedSymbols.txt` | sensor | computacional | `build.sh` (compilação) | sim |
| `ArchitectureTests.cs` / `PopulationArchitectureTests.cs` / `GeographyNamingArchitectureTests.cs` | sensor | computacional | `test.sh` | sim |
| `ReferentialIntegritySweepTests.cs` (por reflexão) | sensor | computacional | `test.sh` | sim |
| `WorldSnapshotTests.cs` (canônico/volátil por reflexão) | sensor | computacional | `test.sh` | sim |
| `WakeEffectRatchetTests.cs` (fração de despertares sem efeito em `scale-sensor.json`, catraca: subir ou descer reprova; #152) | sensor | computacional | `test.sh` (5.000 NPCs: nightly) | sim |
| `rules/simulation-determinism.md`, `rules/database-entities.md` | guia | inferencial | antes da tarefa | — |

### Comportamento
| Controle | Direção | Execução | Onde roda | Sinal p/ LLM? |
|---|---|---|---|---|
| `docs/roadmap/phase-NN-*.md` (## Critérios de verificação) | guia | inferencial | antes da geração | — |
| `rules/eval-criteria.md` (R1–R5, checklist) | guia | inferencial | ao escrever critério | — |
| `GoldenHashesTests.cs` / `UtilityAiHashScenarioTests.cs` | sensor | computacional | `test.sh` | sim |
| Testes `Category=Scenario` (property-based, N anos) | sensor | computacional | manual/nightly | sim |
| `verify-mutation.sh` (o gate reprova de verdade) | sensor | computacional | manual | sim |
| `.specs/features/*/validation.md` (verificador independente) | sensor | inferencial | fim de feature spec-driven | sim |

