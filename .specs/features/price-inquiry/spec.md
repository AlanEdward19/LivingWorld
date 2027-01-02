# Investigar preço em disputa (#1555)

## Comportamento

Uma pessoa recebe preços diferentes para a mesma banca em conversas.
Se próximos no tempo e materialmente diferentes, guarda até duas versões
de fontes distintas dentro do limite de memória. A observação direta
encerra a disputa. Cada versão envelhece e repetir o relato não ocupa vaga.

A hipótese em teste é se a banca distante cobra o bastante a menos
para justificar o trajeto. Cada versão pesa conforme a confiança de quem
ouve em quem contou. A estimativa compete com a da banca próxima e inclui
o custo de ida e volta, ajustado à quantidade que a casa costuma comprar.
Fome ou sede urgente pode adiar a verificação.

A decisão leva à ação de compra existente. Ela gasta tempo em deslocamento.
A observação presencial alimenta a próxima escolha. A pessoa pode comunicar
a nova cotação por meio da conversa existente.

## Critérios

- Relatos incompatíveis de duas fontes coexistem dentro do limite de memória.
- A primeira versão, o conflito, o custo e a confiança mudam a escolha.
- Uma alteração de preço fora de vista fica desconhecida até a observação.
- A observação substitui a disputa e pode ser comunicada.
- Uma disputa salva produz a mesma escolha depois de carregada.
- Medir tempo e alocações por NPC e comparar os mundos padrão.

## Sequência

1. Casos de conflito, custo, confiança e persistência em BiasTests.
2. Estender memória e escolha de banca em BiasMechanic.
3. Rodar testes, medir custo, verificar compatibilidade e abrir PR.
