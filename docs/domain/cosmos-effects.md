# O que o céu faz no mundo (#688)

`CosmosSystem` (diário) calcula a janela seguinte uma vez por ano e anota só o que se vê ou se sente do lugar do mundo. No dia, `SkyDamage`
aplica pelos sistemas que já existem; antes dele, um evento marcado não muda nada na vida de ninguém. Mundo sem o bloco `Cosmos` sai na primeira linha; com o bloco e o céu calmo, o resto do mundo fica
idêntico byte a byte. O lugar do mundo é `Climate.Weather.LatitudeDeg` e `Planet.Tectonics.SiteLongitudeDeg`.
Longitude pedida no mar: ao criar o mundo, a da terra mais próxima fica gravada no lugar dela; ao abrir, nada se refaz (#876).

| No céu | No mundo |
|---|---|
| Impacto perto | mortes por sobrepressão e, ao ar livre, por calor (`NpcDeath`, causa `impacto`); casa que cai ou queima deixa a família sem teto; comida guardada e lavoura queimam; quem sobrevive lembra (`SkyStruck`) |
| Impacto grande, em qualquer lugar do planeta | poeira: esfria o tempo do dia, e por ele a safra, a geada e a neve; some em anos |
| Tempestade solar de `BlackoutNt` ou mais, a `BlackoutMinLatDeg` ou mais | sem rede elétrica por horas: as luzes apagam e não acendem, a geladeira não gela (`Storms.GridUses`) |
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

## Limites
- O frio da poeira passa pelo tempo diário: mundo com `Climate.Weather` desligado não o sente.
- Só casas somem do mapa. Oficina e prédio público ficam de pé e podem perder o estoque.
- Supernova próxima é luz e presságio; a radiação dela não faz dano.
- Árvores e bichos não queimam com o impacto.
