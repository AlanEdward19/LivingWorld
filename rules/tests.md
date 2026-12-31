# rules/tests.md — carregada em: escrever/ajustar testes

O agente **não se autoavalia**. Quem decide "pronto" é o gate: `scripts/verify.sh`, na máquina ou nos checks do PR.

## Regras
- Todo comportamento novo/alterado tem teste antes de concluir a tarefa.
- Nomeie por comportamento: `<unidade>_<condição>_<resultado esperado>`.
- Um assert lógico por teste. Sem rede, disco real ou `DateTime.Now` — o mundo tem
  relógio próprio, use-o. Sem `Thread.Sleep`.
- Bug corrigido entra com teste de regressão que **falha sem o fix**. Prove que falha.
- Rode por `bash scripts/test.sh` (`--watch` no desenvolvimento). Nunca monte o runner.

## Camadas de teste deste projeto
| Camada | O que cobre | Custo |
|---|---|---|
| Unit | Regra isolada: hereditariedade, utility score, preço, invariante de entidade | barato |
| Determinismo | Mesma seed → mesmo hash de mundo. Obrigatório por sistema novo | barato |
| Arquitetura | `Domain`/`Simulation` sem `Random`/`DateTime.Now`/referência a `AI` | barato |
| Cenário | Roda N anos e afere propriedades agregadas do mundo | caro — poucos |
| Fumaça de LLM | Contrato de saída parseia e é rejeitado quando inválido. Provider **fake** | barato |

## Testes de cenário (property-based, não valor exato)
Não asserte "população == 137". Asserte propriedades que precisam valer sempre:
```
after 100 years with seed 42:
  population > 0                     // a vila não colapsou por bug
  no npc has age > maxLongevity      // ninguém imortal
  sum(coins) == initial + minted - burned   // dinheiro não vaza
  every child has two known parents
  no npc employed at a workplace that no longer exists
```
Valor exato muda a cada ajuste de regra e gera teste que só sabe reclamar.

## Corrida compartilhada (ADR-0044)
A mesma simulação (cenário, seed, regras, horizonte) pode servir vários testes: simule uma vez num `Lazy` estático e
entregue **valores observados**, nunca o mundo vivo. Teste que muta o mundo roda num mundo próprio. Toda corrida
compartilhada tem teste de equivalência (hash canônico igual ao da corrida isolada). Sem disco, sem cortar horizonte,
seeds ou asserção; a repetição de um teste de determinismo continua sendo uma simulação nova.
Corrida com horizontes de leitores diferentes (o gate lê o ano 2, um cenário o ano 20): `StagedRun` (Tests.Shared), que
avança o mesmo mundo só até a etapa pedida, em vez de um `Lazy` que simula o horizonte cheio para quem lê o começo (#330).

## O que rodar em cada etapa (#1329)
| Quando | O quê |
|---|---|
| Trabalhando | `bash scripts/test-affected.sh`: compila e roda só o que a mudança alcança, ~1,5 min, e diz o que deixou para o PR. É amostra, não gate |
| Cedo, com o ramo em pé | PR em **rascunho**: `gate`, `client` e `integration` são o gate. Não repita a suíte inteira na máquina |
| Mudou `src/` ou `scenarios/` | `scripts/world-diff.sh` (ou o job `world-diff` do PR) diz quais mundos padrão mudaram. Mudou um que não devia: pare e ache por quê |
| Uma vez por fatia, só se o mundo mudou | prova pesada no CI: `gh workflow run ci.yml --ref <ramo> -f suites=pesadas` |
| Uma vez no fim, se `src/LivingWorld.Simulation` mudou | custo do motor (`compare-simulation-cost.sh`) |
| Uma vez no fim, se o desenho do cliente mudou | FPS (`client-stress.sh --compare`) |
| Toda noite, na `main` | tudo |

`verify.sh` na máquina continua valendo o mesmo para quem quiser. O que cada PR roda ou pula: `docs/harness-ci.md`.

## Tempo do gate (#330)
Teste do gate de rotina que passa de ~2 s ganha `[Trait("Speed", "Slow")]`: a classe começa primeiro (sem cauda) e o
teste sai do `test.sh --fast`; o `verify.sh` roda todos. Medidas e pontos quentes: `docs/harness-speed.md`.

## Número exato do mundo (#583)
Teste que compara com um valor gravado da trajetória (golden, `tests/baselines/`) e fica fora do gate de rotina ganha
`[Trait("Baseline", "World")]` se é conta exata (sem relógio) e curta: `scripts/world-baselines.sh` o confere em todo PR. PR que muda o mundo regrava
com `scripts/refresh-world-hashes.sh` **depois** de juntar a `main` e diz por que mudou; dois PRs somados dão um terceiro mundo.

## Nunca
- Testar contra LLM real no gate. Provider real fica atrás de flag, fora do `verify.sh`.
- `Assert.True(true)` disfarçado: teste que passaria com o código deletado.
