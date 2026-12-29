# Guardar ou vender: o celeiro (#167)

Bloco opcional `Granary` do cenário (`GranaryRules`); exige `CropYear`. Ausente: o celeiro acumula tudo, como antes.

## O problema
Sem decisão, a sobra virava reserva para sempre: em 8 seeds × 12 anos restavam em média 25 meses de comida quando a colheita
nova entrava. Com a decisão, 5,3 meses (12 seeds × 12 anos) e nenhuma morte de fome (20 seeds × 8 anos). As fontes da época falam de quase nada a meio ano.

## A decisão, uma vez por ano, depois da semeadura
1. O lugar lembra as últimas `MemoryYears` safras (colheita menos semente ÷ o que a cidade come num ano). O que os velhos
   contam (`Folklore`) pesa junto.
2. Guarda o que falta até a próxima ceifa, descontado, casa a casa, o que cada uma já tem, mais a margem (`BarnReserveYears`) abaixo da qual
   o preço subiria mais do que custa esperar: ninguém vende em novembro o grão que renderia o dobro em junho.
3. Além disso, guarda mês a mês enquanto o preço que se espera no ano que vem, menos a perda do celeiro, menos o custo de
   guardar (`CarryCostPerYear`), vezes a prudência do dono, paga o preço de hoje. Safra ruim na memória → guarda mais.
4. O que passa vai à venda: primeiro às casas com moeda acima da folga (`HomeCushionDays`), até `HomeStoreDays` de comida. O
   resto vira ração e cerveja (evento `ResourceLost`). O evento `GranarySale` conta a decisão.

Com o bloco, a margem do preço de carestia (AD-191) encolhe conforme a ceifa chega. Sem isso, o celeiro enxuto de junho punha
o pão a 10–20 vezes o preço, e 6 crianças de casa pobre morriam de fome com grão na loja.
O preço é em moeda inteira e agora arredonda para o mais próximo: arredondado para cima, faltar 1% dobrava o pão em 9% a 15% dos
dias, e a moeda das casas ia parar no tesouro da cidade.

A moeda se conserva: o que a casa paga entra no caixa da fazenda.

## De onde vêm os números
- **Sobra antes da ceifa: 0 a 6 meses.** McCloskey e Nash ([1984](https://deirdremccloskey.com/docs/graham/nash.pdf)) concluem
  que os estoques eram muito baixos, porque o juro era alto. Claridge e Langdon ([2011](https://eprints.lse.ac.uk/101317))
  falam em armazenagem modesta. O teto vem de Fenoaltea, até 1,5 ano de consumo no celeiro, ou seja, uns 6 meses de sobra.
- A estimativa por tamanho de celeiro é contestada, porque muito grão ficava em medas
  ([EHS](https://ehs.org.uk/english-farmers-wheat-storage-and-sales-in-the-late-eighteenth-and-early-nineteenth-centuries/)).
- Esses três vêm do resumo da busca; os artigos completos não foram lidos.
- **Escolhidos, sem fonte conferida:** `CarryCostPerYear` 0,3, `PrudenceSpan` 0,2, `Folklore`, `MemoryYears`, `HomeStoreDays`,
  `HomeCushionDays` e `MaxKeepYears`. Foram calibrados para a sobra cair na faixa acima sem ninguém morrer de fome.

## O que se mede
`WildlifeVillageTests.The_barn_carries_what_the_era_carried_and_nobody_starves_for_it`: 10 seeds × 8 anos, com e sem a decisão.
`GranaryTests`: memória, prudência, custo, moeda e grão conservados, recarga do snapshot e erros do bloco.

## Limites
- A decisão é da fazenda. A casa compra, mas não especula, e não há comerciante de grão entre cidades.
- A reserva de vários anos só acontece se o dono decidir guardar, até `MaxKeepYears`.
