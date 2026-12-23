# Plano: a história é de gente (#856)

## Problema

A ninhada, a muda e a morte de bicho viravam fato histórico com os números deles no lugar dos de gente. A #898 (PR 1026) consertou a gravação: o
fato novo diz de que bicho é. Falta o mundo salvo antes dela, em que a biografia, a linhagem, a crônica e o que a cidade conta ainda falam de
filhos e mortes que não existiram. E o nascimento de gente guarda o pai em primeiro lugar.

## Decisões

| Decisão | Escolha | Descartado |
|---|---|---|
| Fato novo | o da #898: traz `Beings`, é lido e não cita ninguém | recusar na gravação, como este PR fazia antes dela |
| Mundo salvo antes | os fatos ficam no mundo (mesmo hash) e o índice de história não os lê | apagar ao abrir: mudaria o hash e o save |
| Como reconhecer o fato antigo | a forma do registro: ninhada tem 3 campos, muda 2, gente 4; morte de bicho é um número só, e vale a hora em que a pessoa desse número morreu | procurar o animal: planta morta sai do mundo, e o arquivo frio de bicho não é salvo |
| Quando a pessoa já saiu do mundo | a data do arquivo frio; sem ele (o snapshot não o leva), os outros fatos: ela morre uma vez só, na morte que só gente tem ou na primeira que sobra, e nunca antes de chegar | só o peso do fato: aceitava o bicho que morreu depois dela |
| Quem varre todos os fatos | pergunta ao índice (`Reads`): linha do tempo, comparação de linhas, verdade, crença, anos da cidade | regra copiada em cada leitor |
| Quem lê | linhagem, biografia, crônica, mente, inspeção e conversão em relato leem pelo índice | varrer todos os fatos a cada morte, como era |

## Critérios

1. Um ano da vila padrão, com crias no log, não gera fato de bicho nem de planta; todo fato de gente continua lido.
2. O fato que já diz de que bicho ou planta é (`Beings`) continua lido, sem ser de pessoa nenhuma, também depois de reabrir.
3. O nascimento de gente traz filho, mãe e pai, nessa ordem.
4. Mundo salvo antes reabre com o mesmo hash; biografia, linhagem, crônica, consulta de verdade e crença ignoram os bichos dele.
5. Relato antigo de ninhada não é contado, e a morte da pessoa de mesmo número não cria outro.
6. O índice é igual antes de salvar, depois de reabrir e depois de o morto ir para o arquivo frio.
7. Custo do motor medido antes e depois.
8. A morte de um bicho nunca é a de quem já foi para o arquivo frio; a pessoa morre uma vez só.
9. A linha do tempo (aberta ou guardada) e a ficha não mostram bicho como gente, e a ficha traz os fatos mais novos primeiro.

## Medidas

A queda no número de fatos por ano veio com a #898 e está no PR dela. Aqui nenhum fato deixa de ser gravado; só o nascimento de gente troca a ordem
dos três números. O custo do motor vai no PR.

## Limite

Universo guardado, lido sem montar o mundo, tem as pessoas gravadas ali, mas não o arquivo frio. De quem não está em nenhum dos dois (também num
mundo aberto com o arquivo frio atrasado) falam os outros fatos. Sobram dois casos: quem foi embora sem deixar fato de morte pode ganhar a de um
bicho, e, se um bicho de mesmo número morreu enquanto a pessoa estava no agregado da cidade, vale a primeira das duas mortes. Abrir o universo com
o arquivo frio em dia resolve os dois.

## Estado salvo e hash

Nenhum campo novo. Mundo com história ligada muda de hash só pela ordem de quem nasce (filho, mãe, pai). Os goldens da vila de código rodam com a
história desligada, e nenhum mudou.
