# Plano: a história é de gente (#856)

## Problema

A ninhada, a muda e a morte de bicho viravam fato histórico com os números deles no lugar dos de gente. A biografia, a linhagem, a crônica
e o que a cidade conta falavam de filhos e mortes que não existiram. O nascimento de gente guardava o pai em primeiro lugar.

## Decisões

| Decisão | Escolha | Descartado |
|---|---|---|
| Onde barrar | na escrita: evento de `fauna-lifecycle` e `flora-lifecycle` não vira `Fact`; o log continua completo | barrar em cada leitor: o próximo leitor esqueceria |
| Mundo salvo antes | os fatos ficam no mundo (mesmo hash) e o índice de história não os lê | apagar ao abrir: mudaria o hash e o save |
| Como reconhecer o fato antigo | a forma do registro: ninhada tem 3 campos, muda 2, gente 4; morte de bicho é um número só, e vale a hora em que a pessoa desse número morreu | procurar o animal: planta morta sai do mundo, e o arquivo frio de bicho não é salvo |
| Quando a pessoa já saiu do mundo | a data do arquivo frio; sem ele (o snapshot não o leva), os outros fatos: ela morre uma vez só, na morte que só gente tem ou na primeira que sobra, e nunca antes de chegar | só o peso do fato: aceitava o bicho que morreu depois dela |
| Quem varre todos os fatos | pergunta ao índice (`Reads`): linha do tempo, comparação de linhas, verdade, crença, anos da cidade | regra copiada em cada leitor |
| Quem lê | linhagem, biografia, crônica, mente, inspeção e conversão em relato leem pelo índice | varrer todos os fatos a cada morte, como era |
| Feito de bicho que mereça crônica | fora daqui: precisa de um fato com número de animal | gravar com número de gente |

## Critérios

1. Um ano da vila padrão, com crias no log, não gera fato de bicho nem de planta; todo fato de gente continua lido.
2. Ninhada, muda e morte de bicho ficam no log e não viram fato.
3. O nascimento de gente traz filho, mãe e pai, nessa ordem.
4. Mundo salvo antes reabre com o mesmo hash; biografia, linhagem, crônica, consulta de verdade e crença ignoram os bichos dele.
5. Relato antigo de ninhada não é contado, e a morte da pessoa de mesmo número não cria outro.
6. O índice é igual antes de salvar, depois de reabrir e depois de o morto ir para o arquivo frio.
7. Fatos por ano, tamanho do mundo salvo e custo do motor medidos antes e depois.
8. A morte de um bicho nunca é a de quem já foi para o arquivo frio; a pessoa morre uma vez só.
9. A linha do tempo (aberta ou guardada) e a ficha não mostram bicho como gente, e a ficha traz os fatos mais novos primeiro.

## Medidas (vila padrão, história ligada, corte 0,4, 10 anos)

| Semente | Fatos | Bytes de fatos | Mundo salvo |
|---|---|---|---|
| 1 | 1.009 → 181 | 166.974 → 34.744 | 2.408.952 → 2.225.564 |
| 2 | 10.892 → 156 | 1.720.270 → 30.405 | 5.170.981 → 3.400.314 |

O custo do motor vai no PR.

## Limite

Universo guardado, lido sem montar o mundo, tem as pessoas gravadas ali, mas não o arquivo frio. De quem não está em nenhum dos dois (também num
mundo aberto com o arquivo frio atrasado) falam os outros fatos. Sobram dois casos: quem foi embora sem deixar fato de morte pode ganhar a de um
bicho, e, se um bicho de mesmo número morreu enquanto a pessoa estava no agregado da cidade, vale a primeira das duas mortes. Abrir o universo com
o arquivo frio em dia resolve os dois.

## Estado salvo e hash

Nenhum campo novo. O mundo novo com história ligada grava menos fatos, então o hash dele muda. Os goldens da vila de código rodam com a
história desligada, e nenhum mudou.
