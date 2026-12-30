# docs/harness-speed.md — tempo do gate (#330, AD-277)

> A CI em partes, com os tempos de um PR (#1329): [harness-ci.md](harness-ci.md).
> Quanto custa cada etapa do `scripts/verify.sh` e onde ainda está o tempo. Índice: [HARNESS.md](../HARNESS.md) §4.
> Remeça ao mexer no gate: `LW_VERIFY_LOGS=<dir> LW_TEST_TRX_DIR=<dir> bash scripts/verify.sh` grava um log por suíte
> (`verify-tempo:`) e um `.trx` com a duração de cada teste.

## Antes → depois (`verify.sh` padrão, mesma máquina)
Máquina da medição: 4 núcleos, 15 GB, .NET SDK 10.0.404, build já feito (no-op), 2026-12-07/08.

| Etapa | Antes | Depois |
|---|---|---|
| check-docs + build (no-op) | ~2 s | ~2 s |
| lint (em paralelo ao Unit) | 98 s, ~3 núcleos (solution inteira) | 36–44 s, 1–2 núcleos (os 29 `.cs` mudados nesta branch) |
| Unit (5.553 testes: 5.550 ok, 3 skip) | 221 s | 142–144 s |
| **Total do verify** | **223 s** | **145–147 s** (2 rodadas seguidas) |
| Unit sozinho, sem o lint ao lado | 187 s (684 s de CPU) | — |
| `test.sh --fast` (laço do dia a dia, 5.506 testes) | — | ~95 s |

O Unit é limitado por CPU: soma ~530 s de teste em 4 núcleos. O xUnit já roda uma coleção por classe em 4 threads; só
duas coleções são seriais (`CosmeticEquivalence`, `Population baseline`), e somam décimos de segundo no gate.

## O que mudou
1. **JIT sem a espera de "partida quieta"** (`DOTNET_TC_CallCountingDelayMs=0` no `test.sh`). O runtime adia a
   promoção do código quente para a camada otimizada enquanto houver método novo sendo compilado; numa suíte de 5 mil
   testes sempre há, e a simulação rodava sem otimização por minutos (os 14 dias do sandbox: 4–5 s cedo na suíte,
   0,4 s no fim). Só muda quando o JIT otimiza, nunca o resultado. Unit sozinho: 187 s → 155 s; CPU 684 s → 553 s.
2. **Corrida compartilhada em etapas** (`StagedRun`, Tests.Shared). `TechDiscoveryTests.Pressure(seed)` simulava o
   horizonte cheio da seed (20 anos para as seeds 4 e 5) para o teste de determinismo que lê só o ano 2; os anos 3–20
   são dos cenários, fora do gate. Agora avança o mesmo mundo só até o ano pedido (2 + 18 + 10, como antes). Teste:
   75–83 s → 3–6 s; classe: ~105 s seguidos no fim da suíte → ~27 s. Equivalência: os cenários `LongTripPressure`
   (hash do ano 20 = o da corrida isolada, seeds 1–10) e `TwoIsolatedVillages` (ano 30) passam lendo a corrida em etapas.
3. **Lint incremental** (`lint.sh`): só os `.cs` mudados desde a base da branch, `whitespace` + `style`; `--full`
   (solution inteira) na CI e no `verify.sh --lote/--full/--nightly`. Os analisadores já valem no build (`-warnaserror`).
4. **`[Trait("Speed", "Slow")]`** nos 43 testes do gate com 2 s ou mais: a classe começa primeiro (o orderer já fazia
   isso com `Category=Scenario`) e o `test.sh --fast` os deixa de fora. Antes, `TechDiscoveryTests` começava aos 81 s
   e fechava a suíte aos 184 s; depois, a suíte termina cheia, sem cauda.

## Mais lentos do gate
| Antes (s) | Teste | Depois (s) |
|---|---|---|
| 75 | `TechDiscoveryTests.Same_seed_gives_the_same_vectors…` | 3–6 |
| 30 | `CharacterBuilderTests.A_sibling_shares_the_parents…` (22 anos, seed 7) | 30 |
| 25 | `PositionalSnapshotTests.Codec_round_trips_many_seeds…` | 4 |
| 17–20 | `BinaryDiffRoundTripTests` (3 testes de 10 anos, seeds 101/303/404) | 2–5 |
| 18 | `MobilityTravelTests.Zeroing_the_pace_bonus…` (2 mundos de 10 anos) | 20–30 |
| 17 | `AgriculturalYearTests.Reapers_take_part…` (16 corridas de 9 meses) | 20–26 |
| 16 | `PlayerOrdersTests.The_weight_comes_from…` | 7 |
| 15 | `CityLayoutTests.A_street_used_by_enough_people…` | < 2 |

(Os tempos de cada teste incluem a disputa por núcleo com os outros três; o que caiu sem mudar o teste caiu pelo JIT.)

## Pontos quentes restantes (sem trocar seed, cortar horizonte ou asserção)
- Os de cima são corridas únicas (seed/regra próprias): não há outra igual para compartilhar.
- Sandbox de 14 dias (`Couple(false, 7, seed)` + 14 dias, seeds 275/11/280): ~23 corridas iguais ou quase em 9
  classes, ~0,4 s cada depois do JIT (~18 s de teste somados). Um cache com observadores compartilhados pouparia ~3 s
  de parede e exigiria reescrever o observador por tick de cada classe: não feito.
- Build com mudança no motor: ~15–50 s antes dos testes (o projeto inteiro, inclusive Integration e LongRunning).

## Noite da CI em paralelo (#521, AD-371)
Antes: o `verify.sh --nightly` inteiro num runner (4 núcleos) passava dos 60 min e era cancelado (de 03/12 em diante só
07/12 e 13/12 chegaram ao fim, vermelhas). Na 1ª matriz (uma suíte por runner, run 50152923102) o século sozinho levou
66,6 min (20 seeds × 100 anos em 4 núcleos) e o Unit inteiro 34 min. Agora cada job roda `verify.sh --nightly --only
<suíte>`, o Unit em `unit` + `unit-scenarios` e o século em 8 shards (4 até a #1393; `LW_CENTURY_SHARD=k/8` grava as corridas; o job
`century` lê as 20 e roda os leitores). Dispatch na branch, run 50165601990 (ubuntu-latest, 4 núcleos):

| Job | Tempo | Limite (min) |
|---|---|---|
| lint · report · integration | 3,0 · 3,0 · 3,8 min | 60 |
| heavy-timing (sensor de 5 mil + razão 10 mil/5 mil, sozinhos no runner) | 6,0 min | 60 |
| longrunning (sem século e sem `Timing`; em 2 partes desde a #1393, com 55 min num runner só) · heavy | 9,9 · 10,4 min | 60 |
| well-century (#583: 20 vilas com poço × 100 anos, tirado do `longrunning`, que ia de 33 min a mais de 60 conforme o runner; aqui, 15,3 min e o `longrunning` 18,9) | a medir no runner | 60 |
| unit · longrunning-performance | 10,9 · 11,8 min | 60 |
| unit-scenarios | 18,0 min | 60 |
| chemistry (120 sementes × 25 anos; 33 min aqui, com a máquina livre; eram 26 no runner com 12 anos) | a medir no runner | 90 |
| century seeds, 8 shards (#1393: 2 ou 3 seeds da vila e 5 mundos das épocas cada; eram 4, de 21 a 29 min) | a medir no runner | 60 |
| century em 3 partes por duração + o veredito da união (#1393: num runner só, 56 min depois da #1346) | a medir no runner | 30 |
| **Noite inteira (caminho crítico: shards + century)** | **23,4 min** | — |

O cenário de referência (20 seeds × 300 anos, #141) entra do mesmo jeito: `reference-seeds` em 7 shards (`LW_REFERENCE_SHARD=k/7`, até 3
seeds, ~40 min de CPU cada na máquina local dividida; tempo no runner ainda não medido) e o leitor `reference`.

O limite de 60 min por job é ~3x o pior medido (folga para runner lento sem esconder travamento); o `century` só lê
arquivo, por isso 30. O custo por NPC-tick do século não regrediu (20 anos, seeds 1–3, máquina local com outros agentes:
96b892b1 2,31–2,58; 978f8da3 2,15–2,80; main 2,00–2,73 us): ele não cabia por ser 20 seeds de 100 anos em 4 núcleos. A
corrida lida do arquivo é a simulada: o ano 10 da seed 1 bate com uma corrida isolada e a natalidade sai o mesmo 61,295…
do runner único. Mais duas noites: 23,7 min (cca1da3f) e 24,6 min (5e86c067, com a main da #524). Vermelhos que ficam são
bugs com issue (ver AD-371). Noite vermelha abre/comenta a issue `nightly-red`.

## A integração fora do verify de rotina (#515, AD-370)
`test.sh --project integration` (636 testes, 2026-12-17, 4 núcleos, máquina dividida com outros agentes): 137 s de relógio e
762 s de CPU; 26 testes passam de 5 s e somam 545 s (cenário de economia 90 s, contrato do `world-subscribe` 79 s, mundo rodando
63 s). O verify de rotina na mesma máquina: 372 s (lint 113 s, Unit 298 s). Somar a integração ao Unit no mesmo gate estoura os
~3 min de #330, então ela roda no CI em jobs próprios (`integration`), em paralelo ao gate: um vermelho dela deixa o
PR vermelho sem alongar a espera. Localmente: `bash scripts/test.sh --project integration` antes do PR que mexe em API, contrato ou cenário.
