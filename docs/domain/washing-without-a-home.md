# Lavar-se sem ter casa (#1223)

Quem chega de fora, sem teto nem parente, ganha a moeda do dia no fim da tarde e gasta tudo em comida. A água do
banho ficava sempre por pagar: a higiene passava dias no zero e tirava 1 de saúde por hora. Em 24 sementes do
sandbox, só 5 dessas pessoas acabavam dez dias com saúde 40 ou mais.

## O que o motor faz
Com `NeedCritical.washWork` no catálogo da casa (`WashWork`, dado):

- **Serviço em troca da água.** Na banca, sem moeda para a água, a pessoa ajuda por `minutes` minutos. O corpo fica
  ocupado (`BodyTask` `washwork`). No fim, a água de um banho sai do estoque da banca e ela se lava ali mesmo.
  Nenhuma moeda anda e a água não nasce: o preço é o tempo. Quem larga no meio fica sem o banho.
- **Quem pode.** Sem teto, com `minAgeYears` anos ou mais, sem moeda para uma unidade de água, e com a água do banho
  no estoque da banca. O corpo com uma ordem do jogador não entra em serviço sozinho.
- **Quando vai.** Na mesma linha em que quem tem casa procura o chuveiro (`seekBelow` da higiene). A ida vem antes da
  conversa, do ócio, da saída de quem não tem emprego e do cochilo de quem tem sono acima de `sleepAbove`; começada,
  vai até o fim. Fome, sede e sono críticos vêm sempre antes.
- **Com a água na mão.** Lava-se logo, em vez de esperar a sujeira tirar saúde e beber a água nesse tempo.
  À beira do rio a água não acaba, e vale a regra da #908: segura até a linha em que perde saúde.
- **A roupa.** Suja, a roupa vestida apressa a sujeira do corpo, e na rua não há cesto nem varal. No banho, a pessoa
  enxágua a peça que já iria ao cesto. Ela gasta como em qualquer lavagem e fica surrada, mas não se desfaz.

Sem a chave `washWork`, tudo fica como antes. Quem tem casa não passa por nada disto.

## Dado
| Campo | Sandbox | O que é |
|---|---|---|
| `minutes` | 60 | quanto dura o serviço (5 a 480) |
| `minAgeYears` | 12 | a idade a partir da qual a banca aceita ajuda |
| `sleepAbove` | 35 | com o sono acima disto, o banho vem antes do cochilo |
| `label` | "Ajudando na banca em troca de um banho" | o que o cliente mostra |

São valores de jogo, não de fonte histórica.

## Medida
24 sementes, dez dias, recém-chegada solta e sem casa: saúde 40 ou mais em 24 de 24 (menor 56); sem a regra, 5 de 24.

## Testes
`WashWork1223Tests`: as 24 sementes com o controle sem a regra; a moeda e a água conservadas; a interrupção; a idade; a
roupa enxaguada; o mundo salvo no meio do serviço; o dado inválido, com o campo no erro.
