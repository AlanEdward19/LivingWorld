# Fase 16 — Potência

**Status**: critérios provados como na tabela, menos os 100 anos (#877); fechar a fase é decisão do dono. O que segue aberto está em "O que falta".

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
| Nenhuma mutação fora do descritor; todo efeito declarado coberto no cenário | `PowersPairedWorldTests` (cada primitiva usada na vila do menu: o custo é cobrado, o efeito acontece, e em quem usa e em quem recebe só mudam os campos declarados, nos outros nada; as 21 passivas, que valem enquanto a pessoa as porta, estão numa lista com quem as lê e o teste de cada uma) |
| Falha cobra o mesmo custo do sucesso (custo + `ResolutionCheck`), 10/10 seeds | `ExtraordinaryCloseoutScenarioTests` |
| `Enabled = false` zera o sistema: nenhum portador, evento ou sistema, e a vila vive igual à que nunca teve o bloco | `PowersPairedWorldTests` · `ExtraordinaryIntegrationTests` |
| Conservação de dinheiro: a cada tick, 10 anos da vila inteira, com os poderes que as pessoas usam por si | `PowersPairedWorldTests` (`Scenario`: corre à noite) |
| Conservação de estoque: a cada tick com só os poderes a correr (90 dias, ativos e passivos), e em volta de cada uso nos 10 anos da vila. O estoque da vila inteira não é conferido: ela planta, come e constrói | `PowersPairedWorldTests` |
| Habilidade não atravessa nascimento; predisposição sim | `ExtraordinaryHeredityTests` · `PowerInheritanceNatalityTests` |
| Mesma seed, culturas opostas → reações de sinal contrário, 10/10 | `PowerConductTests` (o mesmo poder, a mesma testemunha: o afeto dela sobe onde o costume admira e desce onde odeia) |
| Desligar o sistema muda o mundo | `PowersPairedWorldTests` (3 sementes: em 20 dias as pessoas já estão diferentes: saúde, necessidades, lugar, dinheiro ou temperamento) |

## O que falta
- **Token tolerado**: a carga aceita tokens que o catálogo não lista, sem efeito (`movement.levitar:3`) ou lidos como o parecido (`npc.teleportx:5`), por
  decisão da [ADR-0040](../adr/ADR-0040-parser-unico-de-primitivas-do-extraordinario.md). A #64 pede recusa: o dono escolhe.
- **#825** (o tempo real da #693, o poder desde a criação do mundo e os nomes já entraram): aprender a forma no instante, grudar em
  parede e pousar em telhado, lugar relativo à cidade e as sobras da revisão do PR #701.
- **#853**: o que está no bolso dimensional some ou fica preso quando o poder é revogado.
- **#877**: conservação por 100 anos com poderes ligados. Hoje a prova é de 10 anos em 3 sementes, em que a vila usa por si só 10 das primitivas.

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
