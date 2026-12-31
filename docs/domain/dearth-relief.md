# Socorro na carestia: a cozinha do celeiro (#191)

Bloco opcional `Dearth` do cenário (`{"Dearth": {"Kitchen": {}, "Theft": {}}}`). Sem ele o mundo é o de antes, com o mesmo hash.
Vem ligado na vila de código, em `scenarios/default.json`, no sandbox e nos mundos do menu; um pacote também pode mexer nele.
A ração do dia, a semente e o preço continuam em [land-and-harvest.md](land-and-harvest.md).

## O que deu errado antes (AD-182)
Dar grão às casas pobres fazia o socorro virar alvo: a despensa recém-cheia era a mais perto e a menos vigiada. Dar uma ração
comida na hora tirava o furto, mas uma refeição por dia não sustenta quem tem fome. As duas saídas matavam mais que nenhuma.

## A cozinha (`Kitchen`)
Enquanto o celeiro raciona, a fazenda põe comida pronta para fora todo dia.

1. **De onde sai**: da ração do dia, nunca por cima dela. `ShareOfRation` é a fatia que vira comida de cozinha; o resto vai à banca.
   Se falta semente do ano seguinte, a conta do dia já nasce menor. As fazendas da mesma cidade dividem as mesmas bocas e, quando a ração
   não cobre o que as vendas pedem, dividem também a ração: cada uma soltava a da cidade inteira, e o celeiro acabava meses antes da ceifa.
2. **Quem come**: quem tem fome, sem comida em casa e sem moeda para comprar. Vai a pé, até `MaxWalkHours` horas, e come lá.
3. **Quantas vezes**: `MealsPerMouth` refeições por boca por dia. Quem volta com fome é servido de novo.
4. **O rol**: quando a panela não dá para todas as bocas, o celeiro chama pelo nome. Primeiro quem está há mais tempo sem comer dela,
   e o jejum pesa mais em quem aguenta menos (criança, velho). Por `RollHours` horas a panela é de quem está no rol; a sobra é de quem vier.
5. **Quem não vai sozinho** (menor que a idade de ir à fonte, gente de cama): alguém da casa leva `MealsForHousebound` refeições nas
   mãos e dá na boca de quem esperava. Quem leva não come no caminho, nem com fome.
6. **O que a ida não interrompe**: a ida que já começou ou que a sede mandou (a água, a entrega ao vizinho), salvo fome de 95 para cima.
7. **O que se sabe**: de longe ninguém sabe que a panela acabou. Quem chega tarde descobre e conta em casa; no dia seguinte há outra.
8. **Na ceifa**: se o que está em pé dá a semente toda e a mesa até o fim da ceifa, a panela enche do grão cortado no dia, antes da semente.
   Sem isso a panela fechava com o trigo maduro no campo e quem ceifava em jejum deixava metade dele cair. Se o campo não dá para tudo,
   a mesa fica com `TableShareOfReaping` do que se corta: com nada, a vila morria na ceifa e deixava a semente guardada para ninguém.
   A mesa é uma por cidade e vai até a comida de um dia, somando os celeiros de todas as fazendas.
   A metade (0,5) é escolha de projeto, sem fonte. Quase não pesa, porque o limite de um dia vale antes: com 0,25, 0,5 e 0,75 as mortes de fome
   em 24 sementes × 5 anos dão 27, 24 e 24 na vila e 3, 3 e 3 na cidade média (colheita 2,2); 20, 22 e 22 e 30, 30 e 30 (colheita 1,9).
   **Depois de semear**, com a panela aberta, a semente que sobrou volta ao celeiro e entra na ração (#192). Trancada até o outono, uma vila de 40
   morria inteira com 1.700 grãos ao lado. Em 50 sementes × 5 anos na `vila-pequena`: 89 mortes de fome com a cozinha, 214 sem, nenhuma vila extinta.
   **Antes e durante a semeadura** (#1206), a mesa da cidade guarda `FastMealsPerMouth` (0,25: uma refeição a cada quatro dias) por boca até a
   ceifa, sem passar de `TableShareOfReaping` do grão que há. A semeadura não toca nessa parte. Com o celeiro abaixo da metade dela, a fome come da
   semente até completá-la. Sem isso a semeadura levava o último grão, ou 32 pessoas morriam ao lado de 4 mil grãos de semente.
9. **A sede de quem foi até lá**: quem está diante da banca e vê que ela não tem água vai à fonte, mesmo com moeda no bolso.
10. **Nada vai para a despensa como estoque**: o grão guardado fica no celeiro, sob guarda.
11. **Quem pensa em mudar de cidade** compara os dias de comida até a ceifa: a despensa por morador, mais a parte das bocas que a panela serve
    por dia. Quem está sem comida não vai para onde há menos. Pesada só pela despensa, que ali está sempre vazia, a cidade que dava de comer
    parecia sem nada, e as famílias iam morrer de fome num lugar vazio (#1197). Celeiro quase vazio serve quase nada e não segura ninguém.

Sem o rol, a mesma comida matava: quem morava ao lado comia todo dia e quem morava longe, nunca. O corpo morre de jejum seguido, não de
comer pouco; uma refeição a cada poucos dias para todos salva quase todos.

## O furto que compensa (`Theft`)
- **Casa**: só vale a despensa com mais de `WorthDays` dias por morador. A casa tão pobre quanto a do ladrão deixa de ser alvo.
- **Cozinha**: o ladrão apanha até `GranaryReach` refeições do que sobrou para fora, nunca a panela do dia nem o grão trancado. Na hora do
  rol nenhum prato fica solto. Quando um furto levava a panela inteira, 12 das 14 refeições do dia sumiam.
- **Quem acabou de ser socorrido**: a cidade lembra por `ReliefMemoryDays` dias. Furtar dele pesa `ReliefTheftGravity` vezes na
  corte e na fama, e deixa mágoa em quem foi furtado.

## O que se lembra
`DearthLedger`: as cozinhas do dia, o rol, quem comeu e quando, quem leva refeição, quem sabe que a panela acabou e as casas socorridas
há pouco. Vazio em ano normal, fora do snapshot e do hash.

## Medir
`LW_DEARTH=on|off|kitchen|theft` nos relatórios do Workers; depois da vírgula, números trocados (`on,share=0.5,meals=3`).
Em ano normal a cozinha não abre. Para ver uma carestia, baixe a colheita: `LW_AG=yield=1.9`.

## Ver também
- [crime-and-justice.md](crime-and-justice.md): motivo, vigia, queixa e pena
- [economy.md](economy.md): moeda, preço e banca
