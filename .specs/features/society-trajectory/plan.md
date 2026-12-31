# Trajetória da sociedade, fatias A e D (issue #125) [Estado: Implementado]

## Problema

Dá para ler a crônica do mês e a biografia de uma pessoa, mas não a história de uma cidade: como surgiu, o que a mudou, por
que, e o que ficou quando acabou. Esta entrega é o motor (leitura). Rota e tela (fatias B e C) esperam resposta do dono.

## Fluxo

1. `SocietyMilestones` (novo): registro aberto de evento → marco; diz a cidade, o papel dela e a outra cidade.
2. `SocietyTrajectoryQuery` (novo): marcos em ordem de tempo, com a cadeia de causas e os indicadores antes e depois.
   Só com `EngineScope`.
3. `SocietyTaleQuery` (novo): o que os moradores contam, por `HistoryBeliefQuery`. Outro tipo, sem nada do fato.
4. `SocietyLegacyQuery` (novo): herdeira, filhas, técnicas ainda em uso e linhagem viva de uma cidade extinta.
5. `CausalProvenance.ChainOf` (novo): as causas de um evento sem lançar erro quando o log não tem todas.
6. `FactPeople` (novo): deixa fora o fato preso à pessoa errada, até a origem ser corrigida (#856, #969, #970).
7. `FactText` (novo, API): a crônica e a biografia em frases.
8. `Emigrated`, `Starvation` e `Dehydration` passam a gravar a cidade no fim do payload (log antigo continua lido).

## Decisões

| Porta | Escolha | Alternativa recusada |
|---|---|---|
| Fome e partida | episódio: anos seguidos viram um marco com contagem | um marco por morte: a lista vira obituário |
| De onde vêm os eventos | quem chama entrega o log | guardar eventos no mundo: muda o hash e o tamanho do save |
| Indicadores | série do observatório recebida pronta | recalcular aqui: duas contas para o mesmo número |
| Cidade no evento | gravada na hora | a cidade atual da pessoa: errada depois da mudança ou da fusão |
| Fundação sem evento | lida da data e da mãe que a cidade guarda | gravar o evento no emissor: muda o hash de todo mundo que funda cidade |
| Causa ausente | `ChainComplete` falso | lançar erro: a tela inteira cairia por um elo |

## Critérios

1. Fundação, fome e emigração da cidade-filha saem em ordem, e a cadeia da emigração chega à fome e além dela.
2. Ler as três consultas não muda o hash canônico nem o volátil.
3. A visão dos moradores não traz fato que ninguém dali conta, nem quando outra cidade o conta (par de mutação).
4. Sem escopo de motor, trajetória e legado são recusados.
5. Antes e depois são as amostras que cercam o marco; sem série, são nulos.
6. Cidade fundida: a mãe é a herdeira e as técnicas transferidas aparecem como passadas a ela.
7. A linhagem é contada mesmo com pais e avós já arquivados.
8. Log antigo, sem a cidade no evento, ainda situa quem morreu ou saiu do mundo.
9. Morte e cria de bicho, que usam os mesmos números de id, não entram na fome da cidade nem na linhagem.
10. Cidade absorvida guarda o que o mundo viveu enquanto ela existia, e nada de antes ou depois.
11. Toda cidade-filha tem o marco de fundação, com ou sem o evento no log, uma vez só, nela e na mãe.
12. Relato que o registro prende à pessoa ou à cidade errada (surto, despejo, bicho, asteroide) não entra no que os moradores contam nem na biografia dela. A morte de quem já foi arquivado, ou de quem voltou à vida (#217), continua sendo dela.
13. Crônica e biografia dizem uma frase com data e nome; nunca o registro do motor.

## Dado guardado e desempenho

Nenhum campo novo no mundo salvo. A consulta roda fora do tick, linear no log: 41 ms com 200 mil
eventos (melhor de 5). O tick só muda no texto de três eventos raros.
Quando um deles vira fato histórico, o texto entra no hash. Na vila de código isso não acontece, e os hashes gravados não mudam; nos mundos
criados pelo menu a morte por fome e por sede vira fato de propósito, então o hash de uma corrida nova difere do de antes a partir dela.

## Fora de escopo

Rota e tela (B e C). Marcos de cultura, organização, governo e tratado: uma linha no registro quando #115, #116, #117 e #120
entrarem. As causas que faltam nos emissores são da #113. Técnica
esquecida não vira marco e o legado não traz cultura herdada nem organizações que continuaram: o motor ainda não grava nenhum dos três.

**Limite**: a cidade que ficou vazia sem fusão não tem data de fim registrada, então continua recebendo os marcos do mundo inteiro.
