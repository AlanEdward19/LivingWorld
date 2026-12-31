# Quem vem de outro mundo (#697, ADR-0076)

Um mundo habitado acaba, alguém é mandado embora a tempo, cai aqui, é achado e criado por uma família. Cada elo lê o anterior e pode falhar.
Dado: `Cosmos.Events.Exodus` (`ExodusRules`).

| Elo | O que decide | Evento | Onde |
|---|---|---|---|
| Causa | `Events.Ends`: impacto gigante, supernova, estrela que incha, maré | `DistantWorldEnded` | `CosmosEvents` |
| Transporte | civilização no nível `Life.InterstellarStage`; `PerEnd` em média; parte entre o aviso e o fim; tempo e envelhecimento pela relatividade; com `Exodus.Craft`, pode não chegar ([cosmos-voyages.md](cosmos-voyages.md)) | (em `StrangerFell`) | `Exodus` |
| Chegada | mira a maior povoação, com erro `AimErrorKm`, e cai na célula livre mais perto; quem está acordado se assusta | `StrangerFell` | `Strangers.Fall` |
| Descoberta | alguém decide ir, anda até lá e acha; se ninguém vai, quem caiu morre de sede, fome ou frio | `StrangerFound` ou `StrangerLost` | `Landings` |
| Vínculo | `OrphanCareSystem`: laço × meios × generosidade; o achado dá `RescueBond` de afeto a quem achou, que leva a criança a pé até a casa | `OrphanTakenIn`, `StrangerRaised` | `Strangers.Deliver` |
| Consequência | corpo de outra gravidade, linhagem, memória de quem viu e de quem foi acolhido | os de sempre | `BodyGrowth`, `NatalitySystem` |

O fim entra no registro **uma vez**, no dia da primeira chegada, e é a causa de todas as quedas dos que fugiram dele. Quem partiu no primeiro aviso
pode chegar antes: a queda fica sem causa e o fim é gravado no dia em que acontece.

## Onde cai e quem vai (`Cosmos.Events.Falls`, `FallRules`)
- O lugar é escolhido de 1 a 2 dias antes: dentro do mapa, sem água, prédio nem gente. Se alguém entrar nele, a queda vai para o livre mais perto.
- No instante, decide quem está acordado a até `SeenKm`; depois, de hora em hora, quem está a até `NoticeKm`. Chance = `GoChance` + `WillWeight` ×
  (média de abertura e altruísmo − média de aversão a risco e nervosismo), menor com a distância e, por `BusyShare`, em quem está ocupado.
- Não vai: criança, quem dorme, está de cama, com fome ou sede urgente, sequestrado, preso, viajando ou no turno, e o corpo que o jogador conduz.
- Vai um só, o de mais vontade; se morre, some ou não chega em 12 h, outro pode ir. A criança fica onde caiu com as necessidades correndo.
- **Jogador**: a até uma célula aparece "Levar nos braços" (`fallen`/`carry`). Ela anda com ele e fica na casa dele, se tem uma.
- **O casco** (`Exodus.Capsule`, peças de um projeto) vira objeto no chão, sem dono, que ninguém carrega. O adulto que chega sai andando sozinho.
- Quem olha o céu lê tudo antes: [cosmos-events.md](cosmos-events.md).

## O corpo e a herança
`WorldState.Sky.Strangers` guarda, por pessoa, o corpo celeste, a espécie, a gravidade (em g) e a luz (1 = a que a Terra recebe).
- Músculo × (g de lá ÷ g daqui)^0,5 e estatura × a mesma razão^−0,1. A força precisa crescer com o peso; metade do expoente porque a parte que
  vem do uso é a de quem cresce aqui. São estimativas, sem medida publicada para gente.
- Trabalho, passo e luta já leem músculo e altura: a consequência não tem regra própria.
- Filho herda a média dos dois lados. Entre espécies a fertilidade é `Interfertility`, zero por padrão, como na biologia conhecida.
- Genes, personalidade e aparência são sorteios próprios da pessoa. Chega sem nome conhecido: o nome é da cultura de quem a achou, a família é a de quem a cria.

## Frequência medida
Mundos do menu, sementes 1 a 20, 100 anos: 6 chegadas em 4 mundos, de 5 fins; as 6 crianças foram achadas e criadas. Em 60 mundos por 6 séculos: 159, ou 0,44 por mundo e século.
Sem o bloco `Exodus`, ninguém vem (mundo salvo antes dele não muda); os mundos do menu o declaram. `Ends.PerCentury` maior acelera.

## Encaixe com os poderes (#701)
`Stranger.GravityG` e `Starlight` são o ambiente nativo que o efeito `body.native:origin` lê, contra o do planeta daqui. O que mais pode vir com
quem chega, e as outras origens, estão em [power-arrivals.md](power-arrivals.md).

## Limites
- A espécie é gente com outro corpo: sem doença, dieta ou língua próprias.
- A queda não fere nem estraga: o ponto é sempre livre. A pedra que cai com dano é o `impact`.
