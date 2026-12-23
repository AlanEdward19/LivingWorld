# Fase 16 — Potência

**Status**: critérios da fase provados como na tabela; a fase fecha quando o dono concordar. O que segue aberto está em "O que falta".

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
| Nenhuma mutação fora do descritor; todo efeito declarado coberto no cenário | `PowersPairedWorldTests` (cada primitiva usada na vila do menu: em quem usa e em quem recebe só mudam os campos declarados, nos outros nada) |
| Falha cobra o mesmo custo do sucesso (custo + `ResolutionCheck`), 10/10 seeds | `ExtraordinaryCloseoutScenarioTests` |
| `Enabled = false` zera o sistema: nenhum portador, evento ou sistema, e a vila vive igual à que nunca teve o bloco | `PowersPairedWorldTests` · `ExtraordinaryIntegrationTests` |
| Conservação de dinheiro, 10 anos da vila inteira, com os poderes que as pessoas usam por si | `PowersPairedWorldTests` |
| Conservação de estoque: os poderes sozinhos não criam nem gastam (90 dias, ativos e passivos), nem o uso de cada um | `PowersPairedWorldTests` |
| Habilidade não atravessa nascimento; predisposição sim | `ExtraordinaryHeredityTests` · `PowerInheritanceNatalityTests` |
| Mesma seed, culturas opostas → reações diferentes, 10/10 | `ExtraordinaryStateTransitionTests` (o registro da reação) |
| Desligar o sistema muda o mundo | `PowersPairedWorldTests` (3 sementes: em 20 dias a vida das pessoas já é outra, sem contar a configuração) |

## O que falta
- **Token tolerado**: a carga aceita tokens que o catálogo não lista, sem efeito (`movement.levitar:3`) ou lidos como o parecido (`npc.teleportx:5`), por
  decisão da [ADR-0040](../adr/ADR-0040-parser-unico-de-primitivas-do-extraordinario.md). A #64 pede recusa: o dono escolhe.
- **#825**: poder desde a criação do mundo, nomes e o que sobrou do tempo real (#693, entregue: energia, formas, combate e a
  reação da cidade que muda a conduta de quem vê, `CulturalResponses[].Reaction`).
- **#853**: o que está no bolso dimensional some ou fica preso quando o poder é revogado.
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
