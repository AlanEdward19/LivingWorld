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
   Se falta semente do ano seguinte, a conta do dia já nasce menor.
2. **Quem come**: quem tem fome, sem comida em casa e sem moeda para comprar. Vai a pé, até `MaxWalkHours` horas, e come lá.
3. **Quantas vezes**: `MealsPerMouth` refeições por boca por dia. Quem volta com fome é servido de novo.
4. **Quem não pode ir** (criança pequena, gente de cama): alguém da casa leva `MealsForHousebound` refeições nas mãos.
5. **Nada vai para a despensa como estoque**: o grão guardado fica no celeiro, sob guarda.

## O furto que compensa (`Theft`)
- **Casa**: só vale a despensa com mais de `WorthDays` dias por morador. A casa tão pobre quanto a do ladrão deixa de ser alvo.
- **Cozinha**: o ladrão alcança a comida posta para fora no dia, e só ela. O grão trancado não: numa medição em que alcançava, o
  furto furava o racionamento, esvaziava o celeiro e a semente, e as mortes de fome iam a 3,8 vezes.
- **Quem acabou de ser socorrido**: a cidade lembra por `ReliefMemoryDays` dias. Furtar dele pesa `ReliefTheftGravity` vezes na
  corte e na fama, e deixa mágoa em quem foi furtado.

## O que se lembra
`DearthLedger`: as cozinhas do dia (conta e servido) e as casas socorridas há pouco. Vazio em ano normal, fora do snapshot e do hash.

## Medir
`LW_DEARTH=on|off|kitchen|theft` nos relatórios do Workers; depois da vírgula, números trocados (`on,share=0.5,meals=3`).
Em ano normal a cozinha não abre. Para ver uma carestia, baixe a colheita: `LW_AG=yield=1.9`.

## Ver também
- [crime-and-justice.md](crime-and-justice.md): motivo, vigia, queixa e pena
- [economy.md](economy.md): moeda, preço e banca
