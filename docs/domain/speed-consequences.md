# O que a corrida extrema faz aos outros e ao corpo (#1361)

Continuação de [speed-limits.md](speed-limits.md). Vale igual para jogador e NPC, em mundo com arrancada (`Players.Fast.RampS` > 0). As constantes ficam em `Players/HighSpeed.*.cs`.

## O estrondo (`HighSpeed.Boom.cs`)

Acima da velocidade do som daquele ar (`SoundMps`: no frio, menor), quem corre arrasta uma onda. A pressão a cada distância é a de Whitham para um corpo delgado (`ShockKPa`).

| Pressão | O que faz |
|---|---|
| 0,2 kPa | assusta quem está acordado e acorda quem dorme |
| 1 kPa | fere o ouvido (sara em 10 dias) e quebra os vidros do prédio, uma vez |
| perto de 35 kPa | estoura o tímpano: parte da perda fica |

- Dentro de casa chega 30%. A onda pega cada um quando ele passa ao lado, não só onde cruzou o limite.
- `SonicBoom` guarda o lugar e a velocidade, não quem foi: isso só sabe quem viu. O vidro quebrado aponta para ele.
- O NPC amável (`Agreeableness` ≥ 30) fica a 95% do som perto de gente; o outro não se importa.

## Alguém nos braços (`LiftedPeople.cs`)

- Oferta `person` com os verbos `lift` e `putdown`. A força diz quem ele aguenta: 2,6 kg por kg de músculo, vezes `attribute.strength`.
- Quem está desperto só vai se for da casa ou se gosta dele e confia (25 e 25). Desacordado ou quase morto, é levado. Quem outro jogador conduz decide por si.
- O peso tira até metade da velocidade e gasta mais fôlego; arrancada e freada ficam em 4 g, o que um corpo sem poder aguenta.
- Acima de 120 m/s o vento fere quem vai de carona. Num tombo os dois se machucam, e ele cai dos braços.
- No save, é `Npc.Arms` com `Lifted`: as regras das crianças pequenas não valem para ele.

## Além do limite (`HighSpeed.Beyond.cs`)

- `pace` vai até 130. De 101 em diante a corrida passa do teto e ignora a falta de fôlego, e o corpo paga: até 8 de saúde por segundo, na medida do que passa do que ele aguenta agora.
- A chance de apagar cresce com a saúde perdida; quem apaga correndo leva o embalo. Sem saúde, morre, com a causa `uso-de-poder`.
- O NPC que corre por poder acode correndo quem caiu. Por quem ama mais do que teme (`CareFor` ≥ 60), e inteiro (saúde ≥ 50), passa do limite.
- No cliente: dois toques em Shift e a roda do mouse para cima; o medidor fica vermelho.
