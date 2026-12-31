# Postos de trabalho (#223, #253)

Quem trabalha no prédio do ofício não fica empilhado no ladrilho dele: o motor dá a cada trabalhador
um **posto** (célula do térreo, em coordenadas do mundo) com lotação por célula.

## Regra
- Lotação por célula: `PlayerRules.CellCrowd` (3), a mesma que barra o jogador.
- **Lavoura** (oficina tipo fazenda): o posto é uma célula do **campo**, o chão livre em volta da planta
  (sem prédio, sem água; rua só se não sobra campo). Quem lavra não fica dentro do prédio.
- **Canteiro** (#253, AD-288): na lavoura cada lavrador tem o seu, um por canteiro de `PlayerRules.FieldPlotCells` (3) células de lado,
  num reticulado alinhado à planta e até `MaxFieldRing` (48) anéis; a lotação ali é 1 (`WorkStands.LimitOf`). A turma fica espalhada
  pelo campo, a ~4,5 m uma da outra, não um bloco de três por célula. `FieldPlotCells` 1 é o de antes. Sempre há ao menos um posto
  (o 1º anel pode não ter canteiro).
- **Campos** (#253, AD-291): a lavoura grande é vários campos de uma turma (`PlayerRules.FieldCrew`, 8): o campo é um quadrado de
  canteiros bastantes para a turma (3×3 = 13,5 m), com uma faixa da mesma largura até o próximo (pousio, sebe, caminho). Os postos
  saem campo a campo (o mais perto primeiro), então um campo enche antes do próximo e a turma dele trabalha junta. A terra comum de
  37 lavradores fica em 5 campos de até 8, não num bloco de 40 m. `FieldCrew` 0 é um campo só (o da AD-288). `WorkStands.FieldOf`
  diz o campo de um posto (o relatório `LivingCityReport` conta o pico por campo).
- Outros ofícios: células de piso do térreo; quando enchem, o chão em volta.
- Escolha: a célula menos cheia (a mais perto no empate). Sem RNG; só depende da ordem dos NPCs.
- Sem vaga em nenhum posto: o NPC espera fora (sem `Interior`), nunca se empilha.
- **Na chegada** (#638, AD-412): no passo fino quem chega ao posto já de turno entra no canteiro no instante da chegada (a ocupação roda
  também dentro da hora, só para o lote de quem acordou agora e trabalha fora do prédio). Antes esperava de pé na célula da porta até a
  hora cheia: 11–35 corpos numa célula de 1,5 m (o "bolo" diante da porta). Sair, dormir e ficar no posto seguem na hora cheia.
- **A caminho** (#772): no passo fino o posto é escolhido na **saída** (`StandReservation.Hold`, guardado em `Npc.TravelStand`) e a viagem
  acaba nele: a pessoa anda da rua ao canteiro no passo dela e o turno começa quando chega lá. Antes saltava da porta ao canteiro, até 66 m.
  Quem está a caminho já conta na lotação; quem muda de rumo devolve o posto. A folga para sair de casa conta até o posto mais longe da
  turma (`FarthestOf`). O caminho contorna os prédios de pé (`StandReservation.WayTo`), no desenho, na pose e no tempo da ida. De hora em hora, e no mapa de região (célula de ~250 m), nada é guardado: a escolha segue na chegada.
- **Depois do turno** (#354, AD-294): quem segue no lugar de trabalho (conversa com a turma, come, descansa, sai a caminho) fica no
  posto em que trabalhou até sair da célula; não cai na célula única do lugar. `PlayerRules.LingerAtPost` (sim; `false` = sai para a
  célula). Só a pose muda: ações, células, moeda e estoques iguais.

## Onde mora
- `Simulation/Cities/WorkStands.cs` (postos e escolha), `StandReservation.cs` (o posto de quem está a caminho) e `BuildingOccupancySystem` (aplica, hora a hora; a chegada, no instante).
- O posto é gravado em `Npc.Interior` (andar 0, célula local, pode cair fora da planta no campo).
- `NpcVisual.Location` leva o posto de quem trabalha; o cliente desenha onde o motor diz.
- `InteriorProjector` não lista como ocupante quem está no campo (fora da planta).
- `Npc.CurrentLocation` segue na célula do local (presença, rotas e decisão não mudam).
