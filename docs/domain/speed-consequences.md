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
- Cada pessoa e cada prédio o recebem uma vez por passagem, só dentro do alcance, e a corrida inteira é um fato só. Quem vai nos braços dele viaja com a onda e não a ouve.
- `SonicBoom` guarda o lugar e a velocidade, não quem foi: isso só sabe quem viu. O vidro quebrado aponta para ele.
- O NPC amável (`Agreeableness` ≥ 30) fica a 95% do som perto de gente; o outro não se importa.

## Alguém nos braços (`LiftedPeople.cs`)

- Oferta `person` com os verbos `lift` e `putdown`; de quem é levado, `letlift` (deixar) e `getdown` (pedir para descer). A força diz quem ele aguenta: 2,6 kg por kg de músculo, vezes `attribute.strength`.
- Quem está desperto só vai se for da casa ou se gosta dele e confia (25 e 25). Só o inconsciente é levado sem perguntar: caído ou ferido, mas desperto, responde por si. O corpo de outro jogador só vai com o sim de quem o joga.
- Quem acorda nos braços decide de novo: fica, ou pede para descer. Também pede quem tem fome ou sede. Dez segundos sem ser solto é sequestro (`Crime`), com vítima, testemunhas e rancor. Preso, sai dos braços.
- Andar nos braços de alguém é pedir para descer: solta na hora em chão firme; senão segue levado e o relógio corre. Ele não corre num salto, num tombo ou num telhado de que só se sairia caindo. Pular, ir até, agir e pegar objeto esperam o chão; falar, bater, se defender e usar poder, não. Se quem leva morre ou some no alto, quem ia nos braços cai, e ninguém responde por isso. Um pedido de colo sem resposta some em 30 s.
- Solto no alto ou sobre a água, cai pela regra de qualquer queda, e quem soltou responde.
- O peso tira até metade da velocidade e gasta mais fôlego; arrancada e freada ficam em 4 g, o que um corpo sem poder aguenta.
- Acima de 120 m/s o vento fere quem vai de carona; criança aguenta menos (70%; menor de 3 anos, 40%), e quem resiste a pancada resiste a ele. Num tombo os dois se machucam, e ele cai dos braços.
- No save, é `Npc.Arms` com `Lifted`: as regras das crianças pequenas não valem para ele.

## Ver a tempo (#1441)

Quem corre vê no tempo dele: o de uma pessoa, vezes o quanto o mundo lhe anda devagar àquela velocidade, vezes `attribute.reaction-speed`. De quem está à vista no caminho (25 m; 8 m
à noite) ele desvia, se teve meio segundo dele e se o chão segura o desvio. Quem sai de trás de uma casa em cima da hora é atropelado. Contra a parede, e nesse atropelo, a mesma folga
divide o choque: fere e derruba, mas não mata quem está inteiro. Além do limite (`pace` acima de 100) só sobra o reflexo, e a batida mata, a não ser que ele solte antes; o medidor avisa antes.
Quem corre por um poder que não lhe deixa o mundo devagar (`time.scale`) nem lhe dá reação não tem folga nenhuma: a parede o mata também dentro do limite.

Quem solta a corrida e vê uma parede ou alguém antes de onde pararia finca o pé: freia mais, até tantas vezes quanto o tempo dele rende sobre o de uma pessoa, e passa ao lado de quem
está à vista, se há chão ali. Por cima de quem já está caído ele passa. Se só o ombro pegaria numa quina, sai de lado. O que ainda bater é dividido pela mesma folga: soltar nunca é
pior do que continuar.

O que o enfraquece no rumo dele (um emissor de `Origins.Emitters` que corta o poder de uma vez) ele sente a uma parada (`StopM`) da borda: freia, e entra com a velocidade que lhe sobra lá
dentro. O que está ao lado do caminho ou atrás não o segura. A pose diz `weakness`, e a tela avisa. Quem é apanhado de repente (um golpe, algo que veio até ele) cai, como antes.

## A supervelocidade segurada (`HighSpeed.Kept.cs`, #1456)

- O comando de andar com `run` e `pace` acima de 0 a segura, também parado (`FinePose.Hold`). Só soltar a tecla a desliga; soltar o passo freia em 4 m, e encostar em algo só para o corpo.
- Cair também a desliga, e a tecla ainda apertada a liga de novo de pé. Sem notícia de quem joga por uns 2 s da tela dele, o mundo volta ao normal (`KeptIdleMs`).
- Quem a segura se vê a 1,45 vez (`Brisk`) a corrida comum do corpo dele, sem passar da de quem mais corre (`BriskMost`), e o mundo anda essa velocidade dividida pela real. A roda muda a real: o mundo fica mais ou menos lento.
- A mais de 12 m das casas, a velocidade aparece aos poucos: o corpo chega ao que está livre à frente e em volta em não menos de 1,5 s. Perto de casa, gente ou parede, volta.
- Dentro do limite, a curva e o tropeço contam a velocidade que ele vê, e encostar numa parede só o para. Na neve rasa e na lama ele freia escorregando; no gelo, na neve funda e na lama grossa conta a de verdade, e ele cai.
- Parado também custa: fôlego, fome e energia da velocidade que ele segura. Com outro jogador no mundo, o relógio de todos não muda.
- O ritmo do mundo sai de um lugar só (`HighSpeed.ScalePercent`): entre os que pedem o mundo devagar, vale o menor. F com a supervelocidade segurada força o corpo; sem ela, F é dos outros poderes.

## Além do limite (`HighSpeed.Beyond.cs`)

- `pace` vai até 130. De 101 em diante a corrida passa do teto e ignora a falta de fôlego, e o corpo paga: até 8 de saúde por segundo, na medida do que passa do que ele aguenta agora.
- A chance de apagar cresce com a saúde perdida; quem apaga correndo leva o embalo. Quem se força e sobrevive ganha domínio, que soma ao teto. Sem saúde, morre, com a causa `uso-de-poder`.
- O NPC que corre por poder acode correndo quem caiu. Por quem ama mais do que teme (`CareFor` ≥ 60), e inteiro (saúde ≥ 50), passa do limite.
- No cliente: dois toques em Shift, segurando, e a tecla de concentrar (F) com a roda no limite: a roda sozinha para em 100; o medidor fica vermelho e diz que bater mata.

## Armadilhas (`HighSpeed.Snares.cs`)

- Ao anoitecer, arma quem viu o velocista correr, sabe quem é, sofreu nas mãos dele (violência, roubo, morte de parente) e é de planejar (`Conscientiousness` ≥ 40).
- Arma onde o viu ou foi ferido, se há caminho a pé até lá, ou à própria porta: apanha o material, vai andando e arma. Preso, levado, de cama ou ferido não arma. Dura 3 dias (`WorldState.Snares`).

| Armadilha | Quando | O que gasta | Efeito |
|---|---|---|---|
| gelo | abaixo de 0 °C | 1 de água, de casa ou do rio | aderência 0,15 |
| corda | gente de ideias (`Openness` ≥ 50) | a roupa mais gasta que lhe sobra | derruba; some depois de usada |
| gordura | há comida além do que a casa precisa | 1 de comida | aderência 0,2 |
| areia | os outros | chão solto por perto | aderência 0,4 |

- Quem anda passa por cima. Quem corre só vê a corda se tiver meio segundo para isso: 10 m de dia, 3 m à noite, vezes a reação dele.
- Qualquer um que corra ali cai. O mundo guarda quem armou (`SnareSet`), e quem cai só sabe se viu armarem, se lhe contaram ou se o culpado está à vista ao lado; sem saber, não o acusa. A pose traz as que se veem (`snares`), e o cliente as desenha.
- Quem soube na hora responde como a qualquer golpe: ferimento, caso, mágoa e reação. Se alguém viu armarem, a queda de quem não soube espera a notícia (`Snares.Sprung`, até o caso prescrever): se lhe contarem um nome, certo ou trocado, vêm a lembrança, a raiva, a mágoa e o caso, que ele denuncia ou cala, e a reação se o culpado está à vista (`SnareNews.cs`). A família de quem morreu nela também.
- O corpo do jogador, ao ouvir a notícia, só ganha a lembrança e o aviso; o que fazer é com ele.
- Cerco: quem confia em quem armou (ou mora com ele), também o viu correr, está perto e vê a armadilha (ou mora com ele) vai a pé e fecha outro lado do mesmo lugar, a 4 células, até os quatro lados.
