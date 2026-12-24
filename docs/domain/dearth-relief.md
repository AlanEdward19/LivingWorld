# Socorro na carestia: a cozinha do celeiro (#191)

Bloco opcional `Dearth` do cenário (`{"Dearth": {"Kitchen": {}, "Theft": {}}}`). Sem ele o mundo é o de antes, com o mesmo hash.
Vem ligado na vila de código, em `scenarios/default.json` e no sandbox; um pacote também pode mexer nele. Nos mundos do menu está desligado
até o conserto da #1197: com a colheita forçada a render 2,2, a `vila-pequena` perdia mais gente de fome com ele (113 → 263 em 24 sementes).
A ração do dia, a semente e o preço continuam em [land-and-harvest.md](land-and-harvest.md).

## O que deu errado antes (AD-182)
Dar grão às casas pobres fazia o socorro virar alvo: a despensa recém-cheia era a mais perto e a menos vigiada. Dar uma ração
comida na hora tirava o furto, mas uma refeição por dia não sustenta quem tem fome. As duas saídas matavam mais que nenhuma.

## A cozinha (`Kitchen`)
Enquanto o celeiro raciona, a fazenda põe comida pronta para fora todo dia.

1. **De onde sai**: da ração do dia, nunca por cima dela. `ShareOfRation` é a fatia que vira comida de cozinha; o resto vai à banca.
   Se falta semente do ano seguinte, a conta do dia já nasce menor. Duas fazendas da mesma cidade dividem as mesmas bocas.
2. **Quem come**: quem tem fome, sem comida em casa e sem moeda para comprar. Vai a pé, até `MaxWalkHours` horas, e come lá.
3. **Quantas vezes**: `MealsPerMouth` refeições por boca por dia. Quem volta com fome é servido de novo.
4. **O rol**: quando a panela não dá para todas as bocas, o celeiro chama pelo nome. Primeiro quem está há mais tempo sem comer dela,
   e o jejum pesa mais em quem aguenta menos (criança, velho). Por `RollHours` horas a panela é de quem está no rol; a sobra é de quem vier.
5. **Quem não vai sozinho** (menor que a idade de ir à fonte, gente de cama): alguém da casa leva `MealsForHousebound` refeições nas
   mãos e dá na boca de quem esperava. Quem leva não come no caminho, nem com fome.
6. **O que a ida não interrompe**: a ida que já começou ou que a sede mandou (a água, a entrega ao vizinho), salvo fome de 95 para cima.
7. **O que se sabe**: de longe ninguém sabe que a panela acabou. Quem chega tarde descobre e conta em casa; no dia seguinte há outra.
8. **Na ceifa**: se o que está em pé dá a semente toda e a mesa até o fim da ceifa, a panela enche do grão cortado no dia, antes da semente.
   Sem isso a panela fechava com o trigo maduro no campo e quem ceifava em jejum deixava metade dele cair.
9. **A sede de quem foi até lá**: quem está diante da banca e vê que ela não tem água vai à fonte, mesmo com moeda no bolso.
10. **Nada vai para a despensa como estoque**: o grão guardado fica no celeiro, sob guarda.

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
