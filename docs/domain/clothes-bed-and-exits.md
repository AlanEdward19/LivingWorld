# Deitar de pijama, o frio em toda saída e lavar o que falta (#384, #388, #389)

Parte de [clothes.md](clothes.md); continua [clothes-layers.md](clothes-layers.md) (AD-310). Regras iguais para NPC e
corpo do jogador no livre-arbítrio, por dado (AD-311, AD-312).

## Quem deita troca de roupa antes (#384, AD-311)
- **O pijama do cesto ainda se veste**: `rewearUpTo` no tipo (o `sleep`: 2). Sem um limpo, o menos usado do cesto
  abaixo dessa sujeira vai para a cama (o de ontem, mais uma noite); acima, não. O loader o recusa na peça de cima.
- **Sem troca sem fim**: quem veste uma peça suja não a troca por outra do cesto do mesmo tipo (`NeedsChange`).
- **A lavagem do fim da tarde deixa o último de fora**: o último pijama do dono que ainda se veste fica fora da
  máquina se ele deita antes de secar (`BedBefore`, a mesma previsão de cama do #359); de manhã lava.
- **A previsão de cama lê o hábito circular**: `PersonRhythm.BedMin` é negativo antes da meia-noite; `Asleep` o
  normaliza para o dia (antes a cama das 21 h caía no dia anterior e a previsão não a via; vale também para o agasalho).
- **A febre que pede cama** (`BodySymptoms.WantsRest`) pede o pijama como a noite (`Wanted`); quem deita por ela
  troca antes (`OnWake`, NPC e jogador).
- **O guarda-roupa ocupado**: na hora de deitar, com o cônjuge se trocando, a pessoa espera a vez à toa
  (`Wardrobe.WaitsToDress`, como o vaso do #301) em vez de deitar de roupa do dia; o jogador também espera.
- **O cochilo não troca**: o sono acima da linha da cama (`bed.neverAbove`) não pede o pijama (`Rhythm.WantsBed`).

Medida (`BedClothes384Tests`, 14 d, sementes 275/11/280): deitadas na cama de roupa do dia 35 na main (as três
juntas) → 0/0/0 (sem `rewearUpTo`: 4/6/9); cochilos de dia de roupa do dia 2/1/1 (de 7/9/15). `Coat359` da 275
sozinha: o agasalho vestido sujo de vez 10,5% → 2,8% (a noite em que se deitava sem trocar era a que não o lavava).

## O frio vale em toda saída (#388, AD-312)
- **O destino conta**: `Wardrobe.Door(…, to)` e `Outing(…, to)` olham a soleira de casa e a célula do destino (a
  porta do vizinho na visita, o mercado, a loja, o posto do empregador, o destino da viagem a pé), agora e até a
  volta; o tempo muda de uma célula para outra do bairro (a soleira do vizinho chega a 2–5 °C mais fria).
- **Toda saída do prédio**: o passo à toa que cruza a porta para a rua (`MoveOneAmbientStep`) e a ida à rua falar com
  alguém (`SocialInteractions`) passam pela porta como a viagem.
- **O que trouxe fica**: fora de casa o agasalho fica no corpo (não há onde pendurar); na volta da visita ele vem junto.
- **Sem agasalho, fica no abrigo**: o passo à toa que sai de baixo de um teto (o mercado, a loja, a casa) para a rua
  no frio, agora ou na previsão da porta (`layers.lookAheadHours`), sem o agasalho por cima, não é dado
  (`Wardrobe.StaysInFromCold`); a volta para casa é uma viagem e passa pela porta.

Medida (`ColdExit388Tests`, 14 d, as 8 sementes da AD-310): amostras de 10 min no frio fora de casa sem agasalho,
entre quem tem um, 13 na main → 0; sem nenhum (o gasto na lavagem, o novo encomendado chega no dia seguinte) 3, na
123. Controle: dia ameno (`coldBelowC` −30), ninguém leva agasalho.

## Lavar a peça que vai faltar (#389, AD-312)
- **A peça necessária**: `laundry.needAheadHours` (24). `Wardrobe.Needed`: na casa, o último agasalho do dono no
  cesto com frio previsto acordado nesse prazo, e a roupa do turno que sai no prazo sem outra limpa; só conta se a
  lavagem de agora seca antes (o agasalho, antes do frio acordado; a do turno, antes da janela `shiftLeadMin`).
- **Lava por ela**: a cláusula `needed` do plano do dia (passatempo `laundry-needed`, peso 40, depois da sessão) e a
  lavagem antes de deitar (`WashOuterNext`); na máquina a peça necessária entra primeiro (passada 0).
- **O custo**: o uso de sempre da máquina (15 min) ou do tanque; nada de lavar de graça.

Medida (`NeededWash389Tests`, 14 d, 8 sementes): dias com o único agasalho no cesto quando a pessoa precisou dele
(saiu dele sujo, ou estava na rua no frio com ele no cesto) 127 → 43 (Dona Lúcia na 275: 4 → 0); dos que moram sós
(Seu Tomás, Seu Joaquim) 62 → 24; lavagens 373 → 374. Controle: com roupa sobrando, não lava antes (até +2%).
Exausto (`CriticalNeeds.below.sleep`), deita sem lavar: a lavagem fica para a manhã.
