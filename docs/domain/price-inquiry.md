# Como os NPCs investigam preços (#1555)

Quando alguém ouve preços diferentes para uma banca, pode guardar as duas versões.
A segunda fonte precisa ter visto a cotação, a diferença precisa superar a margem
de erro da fala e as observações têm de estar a menos de um dia de distância.
A memória de preços conserva seu limite. Em caso de disputa, a pessoa espera
observar a banca para comunicar sua própria cotação.

Na hora de comprar, os preços em disputa são ponderados pela confiança que
a pessoa deposita em cada fonte. Ela compara o custo total esperado com o
da banca próxima, contando as horas de ida e volta pelo valor do seu trabalho.
Se o ganho esperado compensar o trajeto, visita a banca. A urgência de fome
ou sede pode levar à banca próxima. Na visita de compra, a pessoa vê o preço
e substitui os relatos. Isso pode mudar a banca na próxima compra.

## Como reproduzir

```bash
bash scripts/test.sh --filter 'FullyQualifiedName~BiasTests.A_disputed_price|FullyQualifiedName~BiasTests.The_same_conflict'
LW_MEASURE_SCALE_ONLY=1 LW_MEASURE_POP=1000 bash scripts/compare-simulation-cost.sh ../LivingWorld
```

Os controles dirigidos repetem o desacordo em três seeds, alteram confiança,
urgência e custo do tempo, mudam o preço fora de vista e recarregam o snapshot.
A hipótese testada neste caso é concreta: o preço da outra banca pode tornar
a viagem vantajosa. A observação resolve esse desacordo sobre o preço atual.
A escolha usa o fluxo de provisões existente e a comunicação usa o de conversas.

A comparação de custo cobre uma vila padrão de 1.000 NPCs e três pares
contra `81d8cc2c9`. As medianas foram 1,022 e 1,010 µs por NPC por tick,
ambas com 34.052 bytes alocados por tick. Os seis hashes e tamanhos dos
snapshots coincidiram. O custo de uma cidade com desacordos frequentes
depende da frequência de conversas e disputas, além da densidade de mercados.
