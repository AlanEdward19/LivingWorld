# O que o céu faz no mundo (#688)

`CosmosSystem` (diário) calcula a janela seguinte uma vez por ano e anota só o que se vê ou se sente do lugar do mundo. No dia, `SkyDamage`
aplica pelos sistemas que já existem; antes dele, um evento marcado não muda nada na vida de ninguém. Mundo sem o bloco `Cosmos` sai na primeira linha; com o bloco e o céu calmo, o resto do mundo fica
idêntico byte a byte. O lugar do mundo é `Climate.Weather.LatitudeDeg` e `Planet.Tectonics.SiteLongitudeDeg`.
Longitude pedida no mar: ao criar o mundo, a da terra mais próxima fica gravada no lugar dela; ao abrir, nada se refaz (#876).

| No céu | No mundo |
|---|---|
| Impacto perto | mortes por sobrepressão e, ao ar livre, por calor (`NpcDeath`, causa `impacto`); casa que cai ou queima deixa a família sem teto; oficina em ruína; mata, bichos, comida guardada e lavoura queimam; quem sobrevive lembra (`SkyStruck`) |
| Impacto grande, em qualquer lugar do planeta | poeira: esfria o tempo do dia, e por ele a safra, a geada e a neve; some em anos |
| Tempestade solar de `BlackoutNt` ou mais, a `BlackoutMinLatDeg` ou mais | sem rede elétrica por horas: as luzes apagam e não acendem, a geladeira não gela (`Storms.GridUses`) |
| Supernova a menos de uns 180 anos-luz | radiação por anos: mortes a mais, safra menor |
| Eclipse, cometa, aurora, estrela nova ou corpo vindo, vistos dali | presságio: medo e lembrança (`SkySign`), escalados por `Omens` |
| Fim do planeta do mundo ou da estrela dele (só declarado) | aviso, e ninguém sobrevive |
| Fim de um mundo habitado longe daqui | alguém pode ser mandado para cá: [cosmos-strangers.md](cosmos-strangers.md) |

## Eventos na crônica
`SkySign`, `AsteroidImpact`, `HouseDestroyed` (causa: o impacto), `GridFailure`, `WorldEnded`. Formato do payload em `WorldEventKind`.

## Estado
`WorldState.Sky` (`SkyLedger`, no snapshot e no hash, só com o bloco): até onde a conta foi feita, o que vem por aí, a poeira no ar, o fim do apagão e quem veio de outro mundo. O evento em si
não se guarda: a mesma janela o devolve igual pelo `id`.

## Presságio e conhecimento
`Omens.KnowledgeSkill` é o id da habilidade que explica o céu; quem a tem sente até `KnowledgeCalm` a menos. Sem ela no dado, ninguém sabe explicar.

## O que a queda e a radiação alcançam (#739)
- **Oficina e prédio público** vêm abaixo e ficam em ruína no lugar (`BuildingWrecked`), pelo estrago do bloco `Fire`: o emprego e o caixa continuam, nada se produz até quem
  trabalha ali consertar, e quem morava lá é acolhido. O calor também os incendeia. Mundo sem o bloco `Fire`: ficam de pé e perdem o estoque.
- **Mata e bichos**: a árvore vira toco (e volta a crescer); a planta e o bicho morrem pela mesma curva de casa e de gente ao ar livre.
- **Safra**: com `Climate.Weather` desligado, a poeira tira `Impacts.Effects.HarvestLossPerC` da colheita por grau. A conta é feita ao ler o ano: o sorteio do clima não muda.
- **Supernova perto**: leva parte do ozônio (`Supernovae.Radiation`: 47% a 26 anos-luz, com o quadrado da distância). Enquanto ele não volta, mais gente e bicho morrem
  (`radiacao`) e a safra cai. A mais de 180 anos-luz, nada.

## Limites
- A radiação mata pela taxa do ano; ninguém adoece antes, nem se protege ficando em casa.
