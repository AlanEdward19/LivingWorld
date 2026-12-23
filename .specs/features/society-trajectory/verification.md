# Verificação independente: trajetória da sociedade, fatias A e D (issue #125)

**Veredito: PASS.** Commit `22a30473`. A primeira passada desta verificação, em `b6f34750`, reprovou só por falta de teste: quatro comportamentos
novos podiam ser apagados sem que nenhum teste reprovasse. O commit novo muda só `SocietyTrajectoryTests.cs` (`git diff b6f34750 22a30473 --stat`),
e as seis mutações que sobreviviam agora reprovam. O defeito da verificação anterior (cidade-filha sem marco de fundação) está resolvido.

| Critério | Resultado | Evidência (`SocietyTrajectoryTests.cs`, salvo indicação) |
|---|---|---|
| 1. Fundação, fome e emigração em ordem, com a cadeia | PASS | `A_daughter_city_tells…`; reprova com um elo só e sem o par filha e mãe |
| 2. Ler não muda os hashes | PASS | `Reading_the_three_views…`; reprova se gasta um id; igual nos mundos reais abaixo |
| 3. Moradores não contam o que ninguém dali conta | PASS | `The_tales_never_carry…`; reprova lendo o cânone de outra cidade |
| 4. Sem escopo, recusados | PASS | `The_truth_needs…`; reprova sem cada checagem |
| 5. Antes e depois cercam o marco | PASS | `Indicators_before_and_after…` e, na fundação sem evento, `An_untold_founding…`; reprovam sem cada lado |
| 6. Fundida: herdeira e técnicas passadas | PASS | `A_merged_city…`; reprova sem herdeira, sem a marca e marcando a técnica vinda de outra fusão |
| 7. Linhagem com pais e avós arquivados | PASS | `Descendants_are_counted…`, `The_founders_line…`; reprovam sem fatos e sem pais |
| 8. Log antigo situa quem morreu ou saiu | PASS | `A_log_without_the_city…`; reprova sem o recurso à cidade da pessoa |
| 9. Bicho fora da fome e da linhagem | PASS | `An_animal_that_dies…`, `The_birth_record…`; reprovam sem os filtros |
| 10. Absorvida guarda só o que viveu | PASS | `A_city_keeps…`; reprova sem o corte de antes e no tick da fusão |
| 11. Toda filha tem o marco, uma vez, nela e na mãe | PASS | dois testes novos; reprovam sem a fundação, duplicada, só na mãe, só na filha e no tick 0 |

## Fundação no mundo real (corrida em `b6f34750`)

`default.json` (sementes 1, 2, 3 e 42), `test-civilization.json` e `test-living-village.json`, 40 anos cada, conferidos a cada ano: das 46
cidades-filhas, 6 têm o evento no log. **Todas têm um marco só**, no tick e com a mãe que a cidade guarda, e a mãe lista exatamente as
filhas do mundo e do legado. Nenhum em cidade sem mãe, nenhum duplicado ou fora de ordem. Na semente 2, com 3 anos e a série real, o antes e o depois estão certos; o marco é igual com o mundo salvo e
relido, e com o log cortado no último ano.

## As quatro falhas da primeira passada

| Mutação que passava | Teste que reprova agora | As asserções são honestas? |
|---|---|---|
| Sem antes; sem depois (`SocietyTrajectoryQuery.cs:77`, `:79`) | `An_untold_founding…` | sim: 30 e 24 diferem entre si e da outra cidade (-1) |
| `LastTick` 0; `Count` 0 (`:79`) | `An_untold_founding…` | sim: a cidade nasce no tick 8690, não no 0 |
| Data verdadeira no relato (`SocietyTaleQuery.cs:25`) | `A_tale_carries_the_distorted_date…` | sim: exige um relato com a data errada, então não aprova vazio |
| Passada por qualquer causa (`SocietyLegacyQuery.cs:62`) | `A_merged_city…` | sim: há fusão no log, e a técnica veio da fusão de uma terceira cidade |

Li a mensagem de quatro das seis reprovações: cada uma cai na asserção que devia (sem o antes, por valor nulo). Na data, só 1 dos 13 relatos sai
com a data errada; se a distorção mudar, o teste reprova em vez de passar calado.

## Mutações

46, ligadas por variável de ambiente numa compilação só (as 44 de antes e duas novas: tamanho verdadeiro no relato e nenhuma técnica passada): 45
reprovam. Sobrevive a troca da ordem das filhas em `UntoldFoundings`, que não muda nada (a lista é reordenada depois).

## Comandos

| Comando | Commit | Resultado |
|---|---|---|
| `bash scripts/test.sh --no-build --filter "FullyQualifiedName~SocietyTrajectory"` | `22a30473` | EXIT=0; 38 passaram |
| `bash scripts/build.sh`; `bash scripts/lint.sh` | `22a30473` | EXIT=0 nos dois; lint OK em 17 arquivos |
| `bash scripts/verify.sh` | `b6f34750` | EXIT=0; lint OK; Unit: 7504 passaram, 0 falharam, 5 pulados |
| `bash scripts/world-baselines.sh --no-build` | `b6f34750` | EXIT=0; 2 + 6 passaram |

O `verify.sh` inteiro e as corridas do mundo real não foram repetidos no commit novo: o código do motor é idêntico, só o arquivo de teste mudou.

## Observações

- A crônica escreve o texto cru do fato (`ChronicleGenerationSystem.cs:74`): a morte por fome passa de `7` para `7|fome|<id da cidade>`, como outros eventos já fazem.
- `docs/README.md` ainda não aponta para `docs/domain/society-trajectory.md`.
- As fatias B e C (rota e tela) e o custo do motor não foram verificados aqui.
