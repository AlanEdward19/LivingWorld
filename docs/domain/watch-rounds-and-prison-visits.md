# A ronda da guarda, a hora da corte e a visita ao preso (#1020, #1022)

Dois blocos opcionais dentro de `Crime.Court` ([a corte e a prisão](court-and-prison.md)): `Patrol` e `JailVisits`. Sem o bloco, o mundo é o de antes, com o
mesmo hash. Os mundos do menu que têm corte trazem os dois ligados, com os números padrão (ficam fora `acampamento` e `creatures`). Os números são **escolha de modelo**.

## A ronda (`Patrol`)

- **Turno:** o primeiro guarda começa às `ShiftFrom` (14 h) e fica `ShiftHours` (8 h); o segundo faz o turno antes do dele, e assim por diante. No turno
  ele não vai ao outro ofício. Fome, sede e sono urgentes vêm antes, como para todos. A mudança da casa e a encomenda na estrada
  também, e quem está fora do mapa não vigia. O soldo é o de sempre.
- **Caminho:** as casas e as bancas da cidade, em faixas. De onde está, vai ao primeiro lugar a pelo menos `StrideCells` (24) células, para
  `PauseMinutes` (10) e segue. O segundo guarda anda ao contrário. É a viagem de todo morador: aparece no mapa sem nada novo no cliente.
- **Efeito:** só o guarda de turno, acordado e a até `SightCells` (24 células, 36 m) vê o crime, aparta a briga e tira `NearEffect` (70%) do sucesso do
  furto. Longe dele, nada. O medo de ser pego e a prisão depois da denúncia continuam pela densidade de guardas da cidade.
- **Sem estado novo:** o próximo lugar sai de onde o guarda está. O mundo salvo no meio do turno segue igual.

## A hora da corte (`Patrol.CourtHour`)

No dia da corte, quem julga, o acusado solto e quem denunciou vão ao lugar dela nas duas horas antes das 10 h, e o julgamento é ali. Se quem julga não
apareceu, o caso fica para a corte seguinte, uma vez só (`CrimeCase.Postponed`). O corpo que o jogador conduz nunca é puxado.

## A visita (`JailVisits`)

- **Quem:** parentes próximos, quem mora com o preso e os amigos dele (afeto ≥ `FriendAffection`), adultos e livres. A vítima do caso e quem o denunciou não vão, até o fim
  da pena (`Custody.Victim`, `Custody.Accuser`).
- **Vontade:** por dia, `WillPerDay` × afeto × distância × saudade, menos a mágoa. O parente parte de pelo menos `KinDuty` (30). No máximo `MaxPerDay` (2).
- **A ida** é um encontro ([presença](presence.md)): no tempo livre, a pé, na mesma fila da água entre casas.
- **A comida:** até `FoodUnits` (2), só do que passa de `ReserveDays` (2) dias da casa de quem visita. Sai da despensa, vai nas mãos, fica na cesta do preso
  (`Custody.FoodLeft`). Ele come da cesta antes de comer da casa, então ninguém paga duas vezes. O que sobra na soltura vai para a casa dele ou,
  sem casa, para as mãos dele.
- **O laço:** com o bloco, o preso não convive mais à distância com a casa. A visita renova o laço dos dois lados e tira solidão; cada dia sem ninguém
  soma `LonelinessPerDay`. Bebê que está na cela com a mãe segue convivendo com ela.
- **O jogador:** preso, recebe a visita pelo mesmo caminho. Livre, conversar com quem está preso conta como visita.
- **Dinheiro:** ninguém leva moeda na visita. A fiança segue sendo o único pagamento da família.

## Medido

| O quê | Com | Sem |
|---|---|---|
| Furto consumado, com o guarda perto e com ele longe (20 sementes) | 21% | 73% |
| Lugares em que o guarda esteve por turno (5 dias, passo de 1 h) | 6,1 | 1,9 |
| Perda de laço do preso com a casa em 90 dias (20 sementes, média) | 46,9 | 68,6 |

**Limite:** com um ou dois guardas não há ninguém de turno das 22 h às 6 h.

Testes: `CityPatrol1020Tests`, `PrisonVisits1022Tests`.
