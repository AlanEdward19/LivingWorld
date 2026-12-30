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
