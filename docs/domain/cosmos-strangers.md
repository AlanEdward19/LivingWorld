# Quem vem de outro mundo (#697, ADR-0076)

Um mundo habitado acaba, alguém é mandado embora a tempo, cai aqui, é achado e criado por uma família. Cada elo lê o anterior e pode falhar.
Dado: `Cosmos.Events.Exodus` (`ExodusRules`).

| Elo | O que decide | Evento | Onde |
|---|---|---|---|
| Causa | `Events.Ends`: impacto gigante, supernova, estrela que incha, maré | `DistantWorldEnded` | `CosmosEvents` |
| Transporte | civilização no nível `Life.InterstellarStage`; `PerEnd` em média; parte entre o aviso e o fim; tempo e envelhecimento pela relatividade | (em `StrangerFell`) | `Exodus` |
| Chegada | cai perto da maior povoação, com desvio `SpreadKm`; quem está a até `SeenKm` se assusta | `StrangerFell` | `Strangers.Fall` |
| Descoberta | o adulto mais perto anda a `SearchKmPerHour`; quem caiu aguenta `SurvivalHours` | `StrangerFound` ou `StrangerLost` | `Strangers.Found` |
| Vínculo | `OrphanCareSystem`: laço × meios × generosidade; o achado dá `RescueBond` de afeto a quem achou | `OrphanTakenIn`, `StrangerRaised` | `OrphanCareSystem` |
| Consequência | corpo de outra gravidade, linhagem, memória de quem viu e de quem foi acolhido | os de sempre | `BodyGrowth`, `NatalitySystem` |

O fim entra no registro no dia da chegada: antes disso ninguém aqui é tocado por ele. `GET /cosmos/events?kinds=arrival` lista quem vem, com `lat` e
`lon` nulos: onde cai depende de onde houver gente no dia.

## O corpo e a herança
`WorldState.Sky.Strangers` guarda, por pessoa, o corpo celeste, a espécie, a gravidade (em g) e a luz (1 = a que a Terra recebe).
- Músculo × (g de lá ÷ g daqui)^0,5 e estatura × a mesma razão^−0,1. A força precisa crescer com o peso; metade do expoente porque a parte que
  vem do uso é a de quem cresce aqui. São estimativas, sem medida publicada para gente.
- Trabalho, passo e luta já leem músculo e altura: a consequência não tem regra própria.
- Filho herda a média dos dois lados. Entre espécies a fertilidade é `Interfertility`, zero por padrão, como na biologia conhecida.
- Genes, personalidade e aparência são sorteios próprios da pessoa. Chega sem nome conhecido: o nome é da cultura de quem a achou, a família é a de quem a cria.

## Frequência medida
Mundos do menu, sementes 1 a 20, 100 anos: 6 chegadas em 4 mundos. Em 60 mundos por 6 séculos: 159, ou 0,44 por mundo e século.
Sem o bloco `Exodus`, ninguém vem (mundo salvo antes dele não muda); os mundos do menu o declaram. `Ends.PerCentury` maior acelera.

## Encaixe com os poderes (#701)
`Stranger.GravityG` e `Starlight` têm a forma de `PowerNative(GravityG, Star)`. O ambiente daqui é `CosmosWorld.World.GravityMs2` e
`Home.Insolation(World)`. Artefato e acidente por exposição têm o próprio elo de causa e usam os mesmos eventos do achado em diante.

## Limites
- A espécie é gente com outro corpo: sem doença, dieta ou língua próprias.
- O veículo não vira objeto no mundo; cair no mar não é diferente de cair em terra.
