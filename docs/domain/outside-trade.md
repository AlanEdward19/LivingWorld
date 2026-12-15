# A freguesia de fora do mapa: a oficina e o chamado de fora (#498, #491, AD-357)

O mapa do sandbox tem cinco casas. Uma marcenaria ou um eletricista de bairro de verdade não vive só da rua dele: vende e atende
outros bairros. Isso entra como **demanda agregada em dado**, sorteada pelo RNG semeado do mundo, paga pela **economia de fora**
(o tesouro da cidade, para onde já vai o que o fornecedor cobra, `Shopping.supply`) e sempre **em troca** de algo que sai do mapa
(a peça feita, a peça de reposição, as horas do serviço). A moeda só muda de mão; nunca nasce. Mesma regra para jogador e NPC.
A economia de fora só paga com o caixa acima da próxima aposentadoria da cidade (`CareerWork.OutsideFunds`): a moeda dos
aposentados não vira encomenda de móvel nem chamado de fora.

## A oficina (`careers[].workshop`, cargo no local)
- `keep`: a prateleira. `orders {perDay, hour, backlog, items}`: a freguesia de fora (`items`: objeto → peso).
- As horas que o cargo passa no posto (`CareerWork.AccrueOnSite`) vão para a bancada do empregador (`Workshop.Work`):
  a peça em curso; senão a encomenda de fora mais antiga com material; senão a peça de `craft` do catálogo de comprar
  (`Home.items[].craft {hours, materials}`) com estoque abaixo de `keep` (a de menos estoque, na ordem do catálogo).
  O material sai do estoque da loja ao começar; sem material nem encomenda, a hora passa sem peça (o salário é o mesmo).
- Na hora `hour` de cada dia em que o empregador abre (`places`), chegam as encomendas (binomial com a média `perDay`, cada
  uma de uma peça sorteada pelo peso), se a oficina tem menos de `backlog` abertas e a economia de fora tem o preço.
- Pronta, a encomenda sai do mapa: o tesouro da cidade paga o preço do catálogo ao caixa da loja (`RecordTrade`); a da
  prateleira vai ao estoque. Estado: `CareerLedger.Crafts` (`CraftOrder`: empregador, objeto, preço, começada, feito/pedido).
- O preço da peça feita cobre o custo: horas × salário do marceneiro + material pelo preço do fornecedor, com 50% de margem
  (sofá 100, cama 125, cadeira 30, guarda-roupa 125; `Every_piece_the_store_makes_is_priced_above_the_carpenters_hours_and_the_wood`).
- A loja não faz mais móvel da receita do local (a receita `"4"` do período, 20 de madeira → um de cada peça por dia, saiu):
  o que é feito vem da bancada; o resto (geladeira, TV, planta…) vem do fornecedor de fora (`Shopping.supply`, ~60% do preço,
  até o estoque de abertura). A madeira (40) também tem fornecedor: 40 por semana, 3 moedas a unidade.

## O chamado de fora (`careers[].outsideCalls`, ofício que atende chamados)
- `{perDay, minHours, maxHours, laborPerHour, partResource, partCoins}`. A cada hora do turno, com o corpo no posto, na ação de
  trabalho, sem conserto em curso nem serviço no bairro (um chamado já dele ou uma quebra na casa dele: `HomeRepair.Pending`), o sorteio (`perDay / horas do turno`) traz o chamado.
- O corpo sai do mapa (`CareerWork.IsAway`, `ErrandOf` = `call`) pelo tempo sorteado, que conta como posto; só sai se volta antes
  do fim do turno, se a loja tem a peça (que sai do estoque; a economia de fora paga `partCoins` ao caixa) e se a economia de fora
  tem a mão de obra. Na volta (evento `oc`), recebe `laborPerHour × horas` e segue no posto (a agenda do turno, sem novo despertar); o chamado do bairro
  que chegou nesse meio tempo é atendido depois (`HomeRepair.Dispatch` espera a volta).
- Fora do mapa ninguém conversa com ele (nem no balcão, nem na pausa, nem por perto): `WorkTalk.OnPost` e o alcance social.
- O jogador que conduz o corpo sem livre-arbítrio não sai sozinho. Avisos `call-out` e `call-back` (com a mão de obra).

## O sandbox
- Seu Tomás (`marcenaria`): `keep` 1; 1,5 encomenda por dia aberto, às 9h, até 4 abertas, de cadeira, criado-mudo, mesa, cama,
  sofá, poltrona, estante e guarda-roupa. Paulo (`reparos`): 2 chamados por turno, 1,5–3 h, 12 moedas por hora, peça 61 a 5.
- A peça de reposição (61) sobe de 6 para 12 por semana no fornecedor (os chamados de fora a gastam).

## Medido
Ver AD-357 em [decisions-log](../decisions-log.md). Testes: `Carpentry498Tests` (medida `LW_498_MEASURE=1`).
