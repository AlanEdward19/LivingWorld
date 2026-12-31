# Observatório de civilização (issue #112)

Mede se o mundo está virando uma civilização: roda N seeds por X anos, sem persistência, e amostra o mundo
ao fim de cada ano. **Só lê**: o hash canônico é o mesmo com e sem observatório. Código em
`src/LivingWorld.Simulation/Observation/` (`CivilizationObserver`, `YearEventTally`, `LifeTable`,
`WealthInequality`, `TrajectoryDiversity`) e `src/LivingWorld.Workers/CivilizationReportCommand.cs`.

## Como rodar

```
bash scripts/civ-report.sh [cenário] [seed-inicial] [seeds] [anos] [saída]
# padrão: scenarios/default.json 1 20 10 artifacts/civ-report.json
```

Seeds consecutivas (`seed-inicial` + i) rodam em paralelo; cada uma tem mundo, relógio e sink próprios. A saída
é byte-idêntica para a mesma entrada (sem data nem duração). 1 ano = `Calendar.HoursPerYear` ticks (8640 no
calendário padrão de 12 meses × 30 dias × 24 horas).

## Formato do JSON

```
{ "scenario": "default.json",
  "seeds": [ { "seed": 1, "years": [
      { "year": 1, "tick": 8640, "world": { metric: número },
        "cities": [ { "id": "<guid>", "metrics": { metric: número } } ] } ] } ],
  "summary": { "seeds": 20, "years": 10,
               "final": { metric: { "min", "mean", "max" } },
               "diversity": { "index", "seeds", "years", "byMetric": { nome: número } },
               "individuals": { metric: { "median", "min", "max" } } } }
```

`individuals` (também por semente) é o [índice de vivacidade das pessoas](npc-liveliness.md) (#143).

Contrato congelado em `tests/contracts/shape.civ-report.json`. `final` resume o último ano do mundo entre as seeds.

## Métricas (cidade e mundo)

| Chave | Significado |
| --- | --- |
| `population`, `population_materialized`, `population_pool` | vivos: materializados + pool agregado |
| `births`, `deaths` | do ano, só NPC (sink de eventos `NatalitySystem` e `NpcDeath`) |
| `deaths_hunger_thirst`, `deaths_disease`, `deaths_age`, `deaths_other` | por causa; somam `deaths` |
| `age_mean`, `age_median` | idade dos materializados (o pool não tem idade) |
| `life_expectancy_at_birth` | tábua de período do ano; 0 = indefinida (ano sem mortes); ruidosa em população pequena |
| `gini` | carteiras materializadas + pool como um bloco uniforme |
| `treasury` | tesouro da cidade (soma no mundo) |
| `unemployment_rate` | adultos materializados sem `Employer` / adultos materializados |
| `workshops`, `buildings` | oficinas e prédios da cidade |
| `technologies` | tecnologias adotadas (no mundo: com ao menos uma cidade adotante) |
| `organizations`, `organization_members`, `organization_treasury`, `organizations_past_first_leader` | vivas, filiações, moeda nas caixas e as que já trocaram de líder; só com o bloco `Organizations` ([organizations.md](organizations.md)) |

Só no mundo: `cities_active`, `cities_founded` (fundadas no ano), `cities_merged` (eventos `CityMerged`),
`population_delta`, `net_migration` (= Δpopulação − nascimentos + mortes, resíduo; emigração do pool), e
`population_unassigned` (vivos fora de cidade ativa; deve ser 0).

Com o bloco `CultureValues` (#115), por cidade: `culture` (id da cultura da maioria), `culture_distance` (à referência dela),
`culture_distance_neighbours` (média até as outras cidades), em pontos de 0 a 100, e `culture_axis_<id>` (o perfil, um por eixo
do cenário); no mundo: `cultures` (culturas dominantes distintas). Sem o bloco, nenhuma dessas chaves existe.

Extensão: governo e crime entram como chaves novas (`metric → valor`), sem migração.

## Diversidade de trajetórias

`TrajectoryDiversity.Compute` mede o quanto as seeds divergem. Para cada métrica (população, cidades ativas,
Gini, tesouro per capita, tecnologias) cada série é dividida pela média absoluta de todas as seeds e anos
(escala relativa); a distância entre duas seeds é a média, por ano, de `|a − b|`; o índice da métrica é a
média sobre os pares de seeds, e o índice geral, a média das métricas. Mundo congelado dá 0; séries
embaralhadas dão > 0. Baseline do gate em `tests/baselines/civilization-diversity.json` (20 seeds × 10 anos
do cenário padrão), regravado só por `scripts/refresh-world-hashes.sh` e conferido em todo PR (`scripts/world-baselines.sh`, #583).

## O cenário de referência de séculos (#141)
`scenarios/test-civilization.json`: 100 pessoas em três vilas, 20 seeds × 300 anos. `ReferenceCivilizationTests` cobra a cada ano que
alguma cidade tenha gente, que ninguém passe da longevidade máxima e que a moeda se conserve, e compara a diversidade com o bloco
`Reference` do mesmo baseline. São ~40 min de CPU por seed, então só a noite da CI roda, em sete shards de até três seeds
(`reference-seeds`), e o job `reference` lê os arquivos.

Nenhuma oficina dali tem dono, e o lucro vai à cidade. Com `Circulation.CityPurse` (#168) ela o reparte entre as casas. Sem isso o cofre junta
97% da moeda em 50 anos, o adulto do meio fica com ~50 moedas, ninguém junta para casar (#192) e 5 das 20 vilas acabam antes do ano 300.

A lavoura tem vagas contadas: perto de 250 pessoas um ano ruim vira fome. Quem trabalha na própria cidade não a larga por outra que também passa
falta (`MigrationSystem`); sem essa regra a semente 10 se mudava inteira de uma vila faminta para outra e morria em oito anos.

- Rodar uma parte aqui: `LW_REFERENCE_SHARD=0/20 LW_REFERENCE_DIR=<pasta> bash scripts/verify.sh --nightly --only reference` (seed 1).
- Conferir as 20 corridas de uma pasta: o mesmo comando, só com `LW_REFERENCE_DIR`.
- Mudou o mundo de propósito: baixe os artefatos `reference-runs-*` de uma noite na branch e rode `bash scripts/refresh-reference.sh <pasta>`.
  O script só aceita um mundo em que as propriedades passam. Diga no PR por que mudou.
