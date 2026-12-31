# Verificação independente: a história é de gente (#856)

Commit `48bb0d30`, sobre a `main` em `09ef0571`. Data: 2026-12-23. Quem verificou não escreveu o código.

**Veredito: PASS.** Mundo salvo antes da #898 abre com o mesmo hash, sem bicho lido como gente e sem perder fato de gente.
Falta o CI deste commit, que ainda não foi publicado.
A ponta seguinte, `28c59577`, só junta a `main`: a entrega é igual linha por linha, mas não rodei nada nela. Há um teste a acrescentar (R1), que não segura a entrega.

## O que reprovou antes e como está

| Achado | Commit | Agora |
|---|---|---|
| Morte de bicho virava a de quem foi para o arquivo frio (30 no ano 25) | `e9bddfd0` | 0 |
| Linha do tempo e comparação de universos liam todos os fatos | `e9bddfd0` | perguntam ao índice |
| Seis mutações sobreviviam | `e9bddfd0` | reprovam |
| Arquivo frio atrasado (gravado depois do banco) apagava a morte real de alguém | `de550557` | a morte fica |
| Universo guardado trocava a morte real pela do bicho | `c5bcb078` | a morte fica |
| `FactsOf` abria o save três ou quatro vezes | `d93ce6c7` | abre uma |

## Critérios do plano

| # | Resultado | Prova |
|---|---|---|
| 1. Um ano sem fato de bicho antigo; gente lida | PASS | Teste do autor; índice de 12 anos lê 231 de 231 fatos |
| 2. Fato com `Beings` é lido e não é de ninguém | PASS | `NatureFactsTests` e teste do autor, com corte baixo; mundo antigo que seguiu vivendo, em sonda (R1) |
| 3. Nascimento segue como na `main` | PASS | `SignificanceCalculator` igual ao da `main`. A ordem saiu do escopo, por decisão da orquestração |
| 4. Mundo antigo: mesmo hash, sem bicho | PASS | Tabela dos saves |
| 5. Relato antigo não contado, nem outro criado | PASS | Testes do autor |
| 6. Índice igual antes, depois de reabrir e depois do arquivo | PASS | 12 anos, um a um, com mortes por fome, volta à vida (#217) e nova morte; com e sem arquivo frio |
| 7. Custo do motor medido | **Não provado aqui** | O plano manda para o PR. Pelo código, o caminho do tick não ganhou varredura |
| 8. A pessoa morre uma vez só | PASS | Tabela dos saves, menos o caso do limite abaixo |
| 9. Linha do tempo e ficha sem bicho, mais novos primeiro | PASS | 36 testes de integração; mutações 19, 20, 47 e 62 |

## Mundos salvos pela `main` antiga

Gerados em `6078d819`; a origem de cada fato veio do log. Cada save foi aberto sem arquivo frio, com ele e lido como universo guardado.

| Mundo | Saves | Fatos no último | De bicho ou planta | Vazaram | Gente perdida | Hash |
|---|---|---|---|---|---|---|
| Vila padrão, semente 1, até 25 anos | 21 | 1.283 | 828 | 0 | 0 | igual |
| Vila padrão, semente 2, até 25 anos | 21 | 24.140 | 23.735 | 0 | 0 | igual |
| `scenarios/default.json`, até 25 anos | 25 | 29 | 0 | 0 | 0 | igual |

## Custo de abrir

A máquina estava dividida: vale a proporção, não o número.

- Releitura da história: linear. 80 mil fatos com 20 mil voltas à vida levam 41 ms (eram 336 ms, quadráticos, em `de550557`).
- `FactsOf` (medido em `74226d04`, trecho igual ao final), contra ler só os fatos, como a `main`:

| Save | Só os fatos | `FactsOf` | Montar o mundo |
|---|---|---|---|
| 24 mil fatos, 214 pessoas | 613 ms | 1.029 ms | 1.873 ms |
| 4.000 pessoas, com dúvida | 1.873 ms | 2.429 ms | 5.047 ms |

O que passa da `main` é a leitura das pessoas e a separação dos fatos. É fora do portão e só na linha do tempo guardada.

## Mutações (uma por vez, testes filtrados)

- **Reprovadas em `74226d04` (13)**: 09 sem `WrittenWhileAlive`; 31 `Arrival` só do próprio; 33 `Undone` nunca; 40 `HasDoubt` nunca; 42 arquivo frio não relê;
  43 ausente do arquivo vale como vivo; 47 guardado sem filtro; 60 sem a volta; 61 sem o registro com ela viva; 62 guardado sem as pessoas;
  64 dúvida com `Beings`; 65 `ReadTree` sem o diff; 66 sem as mortes que só gente tem.
- **Reprovadas em commits anteriores (6)**: 07 e 08 (`d93ce6c7`); 16, 19, 20 e 30 sem `Arrival` (`de550557`).
- **Sobreviveu com efeito (1)**: 63, a releitura sem pular `Beings` (R1).
- **Sobreviveu sem efeito (1)**: 38, equivalente ao original.
- **Não rodadas, por carga da máquina**: conferência dos dias em `Undone` e o filtro de verdade, crença, comparação e anos da cidade.

## Recomendações

- **R1. Falta um teste para o mundo antigo que segue vivendo.** `PeopleHistory.cs`, `facts.Where(f => f.Beings is null)`. O código acerta; sem esse
  filtro, o fato novo some ao reabrir e nenhum teste acusa. Minha sonda: no mesmo mundo, `Birth` "1|2|3" antigo e novo; reabrir e conferir `Reads`.
- **R2. O plano diz que ninguém lê a ordem do nascimento; há dois leitores**: `PlayerDiary.cs:49` (o "outro" é o primeiro que não é a pessoa) e
  `DistortionEngine` (troca os dois primeiros). Nada mudou contra a `main`; é só o texto.

## Limite aceito

O texto do plano é honesto. No segundo caso (bicho morto com a pessoa no agregado), a morte real dela pode sumir se ela já foi arquivada e o universo
está guardado, ou se o arquivo frio está atrasado. Só pelos fatos não dá para decidir. Não apareceu em nenhum dos 67 saves; abrir com o arquivo em dia resolve.

## Comandos em `48bb0d30`

Testes filtrados de história, mente e linhagem, com as sondas: saída 0 (74 passaram, 1 pulado). Integração, `MultiverseServiceTests` e
`EntityInspectionEndpointTests`: saída 0 (36). `check-docs.sh`: saída 0. `verify.sh`: não rodou, a pedido; fica para o CI.
