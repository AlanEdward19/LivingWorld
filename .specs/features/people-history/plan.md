# Plano: a história é de gente (#856)

## Problema

A ninhada, a muda e a morte de bicho viravam fato histórico com os números deles no lugar dos de gente. A biografia, a linhagem, a crônica
e o que a cidade conta falavam de filhos e mortes que não existiram. O nascimento de gente guardava o pai em primeiro lugar.

## Decisões

| Decisão | Escolha | Descartado |
|---|---|---|
| Onde barrar | na escrita: evento de `fauna-lifecycle` e `flora-lifecycle` não vira `Fact`; o log continua completo | barrar em cada leitor: o próximo leitor esqueceria |
| Mundo salvo antes | os fatos ficam no mundo (mesmo hash) e o índice de história não os lê | apagar ao abrir: mudaria o hash e o save |
| Como reconhecer o fato antigo | a forma do registro: ninhada tem 3 campos, muda 2, gente 4; morte de bicho é um número só, de quem está vivo, morreu em outra hora ou nem nasceu | procurar o animal: planta morta sai do mundo, e o arquivo frio de bicho não é salvo |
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

## Estado salvo e hash

Nenhum campo novo. O mundo novo com história ligada grava menos fatos, então o hash dele muda. Os goldens da vila de código rodam com a
história desligada; se algum mudar, os valores antigos ficam e a diferença vai no PR.
