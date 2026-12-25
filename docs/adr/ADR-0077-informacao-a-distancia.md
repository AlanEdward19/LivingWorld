# ADR-0077: A informação à distância como grandeza do motor

- **Status**: aceito em 2026-12-24 pela orquestração, que declara agir por delegação do dono; reversível. Entra **desligada por padrão**, como
  primeira parte da #187; ligar nos mundos novos é a #1271
- **Data**: 2026-12-23
- **Decisores**: orquestração (por delegação do dono), agente da #187

## Contexto
O socorro entre casas (`MutualAidSystem`) sabia de tudo na hora: a mãe a 2 km mandava comida no dia em que faltava, sem ninguém avisar. Sem
espera não há por que inventar um meio de avisar, e a #187 pede que a invenção à distância nasça da necessidade, em cadeia rastreável, sem
técnica escrita no código.

## Decisão
**A necessidade de uma casa tem de chegar a quem mora longe.** Um recado tem origem, destino, meio, saída e chegada. Só ajuda quem soube.

- **Bloco opcional `Invention.Signals`, desligado por padrão.** Ausente, o mundo é o de antes, byte a byte.
- **Contato**: até `ContactM` as casas se sabem, como antes. Além disso, só por recado: comida, água, moeda e a ajuda do vizinho distante, que é avisado como o parente.
- **Quem não pode sair é notado**: a casa sem ninguém apto, e a criança ou o doente com sede, são vistos por quem mora a até `NoticeRangeM`.
  Cortar isso no contato matava de sede quem ficava só em casa isolada.
- **Presença**: ouve quem está em casa. O ausente (viagem, cadeia, cativeiro) é avisado na volta por quem ficou. Sem ninguém lá, o recado se perde
  e a casa manda outro. Não bate nem leva quem está de cama, preso ou conduzido por jogador; quem cuida de um idoso bate, mas não sai.
- **Meio é física, não lista**: qualquer oco percutido que se ouve além da voz serve. O alcance sai da cavidade, da massa da parede e do ar.
- **Código combinado**: o toque só quer dizer algo entre casas que o combinaram, e isso se combina quando alguém vai a pé.
- **Espera vira frustração, uma vez por pessoa e dia**, na mesma régua das outras invenções. Chamar dez parentes não cansa dez vezes.
- **Estado canônico em `SignalLedger`**, nulo até o primeiro recado. Recados ordenados por casa e pessoa; os velhos saem todo dia, e os
  códigos de casas que acabaram, todo mês. Os índices são derivados e não vão para o mundo salvo.

## Alternativas consideradas
| Opção | Por que não |
|---|---|
| Ligar nos mundos novos já | muda o socorro de todo mundo regional antes de o dono decidir; as constantes ainda estão "a conferir" |
| Um item "tambor" no catálogo | é a técnica escrita à mão que a issue proíbe |
| Mensageiro andando no mapa | custo por passo e disputa com a rotina; hoje conta como pessoa ocupada na ida e na volta |
| Raio de socorro menor, sem recado | corta a ajuda distante em vez de atrasá-la; nada nasce da espera |

## Consequências
- **Positivas**: a decisão de socorrer aponta para o recado que a causou; a cadeia recipiente → toque → toque melhor nasce sozinha.
- **Custos**: a casa sem ninguém apto (só crianças, gente de cama) depende de alguém a até `NoticeRangeM` notar; mais isolada que isso, só a
  esmola. Medidas de população e custo no PR #777.
- **Limites**: comida e moeda chegam na hora depois da decisão; preço, fama, escrita, fio e onda ficam em issues próprias; a esmola da cidade
  segue sem recado.
