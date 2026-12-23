# Fase 16 — Potência

**Status**: aceite da issue #64 provado; a fase fecha quando o dono concordar. O que segue aberto é das issues #693 e #825 (abaixo).

> **Estado real (2026-12-23, issue #64)**: efeitos/custos são tokens de dados resolvidos por `IExtraordinaryMechanic`; os
> atributos do NPC vivem numa tabela única (`NpcStatAccessors`). O catálogo (`ExtraordinaryPrimitiveCatalog`) é derivado do
> registro, e a carga recusa token que nenhuma mecânica aceite. `GET /authoring/extraordinary/primitives`
> ([ADR-0070](../adr/ADR-0070-pacotes-de-dado.md)) publica o catálogo inteiro.

**Objetivo**: mutante/mago/artefato/implantado viram **um modificador declarado** sobre sistemas
existentes (fonte, efeito, custo, probabilidade, falha, consequência social), conservando
dinheiro/recursos. Critérios finais: `rules/eval-criteria.md`.

## Tasks
1. **`Extraordinary.Enabled` por mundo**: desligado = zero portadores/aquisição/manifestação no caminho quente.
2. **Descritor como dado de cenário** (`powers.md`): sem enum de poder; eixos consultáveis por reflexão.
3. **Modo** (`Passive`/`Active`/`Triggered`/`Conditional`) decide disponibilidade.
4. **Confiabilidade**: `Guaranteed` sem RNG; `ResolutionCheck` via ADR-0011/ADR-0005.
5. **Custo opcional no uso** (não no sucesso). `Costs = []` válido. Falha nunca no-op quando há `ResolutionCheck`.
6. **`PowerAcquisitionRule` declarativa** + progressão opcional; nunca `RandomlyGivePower`.
7. **`ManifestationStateDescriptor` opcional** (transformação); permanente com `RequiredState = none`.
8. **Vulnerabilidade intrínseca** ≠ contramedida (Fase 24).
9. **Predisposição herdável** (Fase 6); habilidade de poder **nunca** no nascimento.
10. **Reação social pela cultura** (`society.md`) — o poder não carrega a reação.
11. **Escassez de cenário** (ADR-0010); portador no LOD agregado como contagem.
12. **Cenário `test-powers` pareado** (+ `test-extraordinary-disabled`).

## Critérios de verificação
| Critério | Prova |
|---|---|
| Nenhuma mutação fora do descritor; todo efeito declarado coberto no cenário | `PowersPairedWorldTests` (cada primitiva do catálogo usada na vila do menu) · `ExtraordinaryCloseoutScenarioTests` |
| Falha cobra o mesmo custo do sucesso (custo + `ResolutionCheck`), 10/10 seeds | `ExtraordinaryCloseoutScenarioTests` |
| `Enabled = false` zera o sistema: nenhum portador, evento ou sistema, e a vila vive igual à que nunca teve o bloco | `PowersPairedWorldTests` · `ExtraordinaryIntegrationTests` |
| Conservação: dinheiro/estoque só por transação/cunhagem/destruição, 10 anos | `PowersPairedWorldTests` (vila inteira) · `ExtraordinaryCloseoutScenarioTests` |
| Habilidade não atravessa nascimento; predisposição sim | `ExtraordinaryHeredityTests` · `PowerInheritanceNatalityTests` |
| Mesma seed, culturas opostas → reações diferentes, 10/10 | `ExtraordinaryStateTransitionTests` (o registro da reação) |
| Desligar o sistema muda o hash canônico em 10 anos | `ExtraordinaryCloseoutScenarioTests` · `PowersPairedWorldTests` (a vida das pessoas, sem contar a configuração) |

## O que falta
- **#693 (PR #701)**: poder em tempo real e a reação que muda a conduta de quem vê (hoje ela é só registrada).
- **#825**: poder desde a criação do mundo, nomes e o que sobrar do #701.
- **#853**: o que está no bolso dimensional some ou fica preso quando o poder é revogado (depois do #701).
- Conservação por 100 anos com poderes ligados: hoje a prova é de 10.

## Resoluções de ativação
- Tempo bloqueado até Fase 18. Longevidade reagenda morte com cadeia causal.
- Portador agregado usa stream da região. Atenção hostil = evento genérico (Fase 17).
- Prevalência é parâmetro/baseline, não gate.

## Fora do escopo
Fases 17–19/12. Escassez sem gate (ADR-0010).

## Ver também
[powers.md](../domain/powers.md) · [npc.md](../domain/npc.md) · [society.md](../domain/society.md) ·
[genetics-and-family.md](../domain/genetics-and-family.md) · [simulation-lod.md](../domain/simulation-lod.md) ·
[ADR-0010](../adr/ADR-0010-potencia-como-modificador-unificado.md) ·
[ADR-0005](../adr/ADR-0005-simulacao-deterministica-semeada.md) ·
[rules/eval-criteria.md](../../rules/eval-criteria.md)
