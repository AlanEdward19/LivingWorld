# A viagem até aqui (#1179)

Quem foge de um mundo que acaba ([cosmos-strangers.md](cosmos-strangers.md)) vem numa nave que pode falhar. Dado: `Cosmos.Events.Exodus.Craft`
(`CraftRules`). **Sem o bloco, todos chegam no instante de antes**, e o mundo salvo antes dele não muda.

## Como se calcula
A viagem é função da semente, do dado e da **lista de ordens** guardada no mundo (`Sky.Orders`). Nada anda por tick: `Passage.Of` faz a viagem
de uma vez, de acontecimento em acontecimento, e `Passage.At(ms)` diz como a nave está num instante. Uma ordem nunca muda o que já houve.

| Campo | O que é |
|---|---|
| `ExhaustVelocityC` | velocidade de escape do motor (fração da luz) |
| `FuelMargin`, `SupportMargin` | tanque e suporte de vida na partida, em vezes o que a viagem pede |
| `BuildDays` | dias, entre o aviso e a partida, para fazer a melhor nave possível |
| `RadiationSvPerYear`, `Shielding`, `HealthPerSv` | dose por ano a bordo, quanto o casco barra, saúde perdida por Sv |
| `StretchLy` | tamanho do trecho em que cada perigo é sorteado |
| `FoundPerYear`, `DriftYears` | quem fica à deriva: chance por ano de ser achado, e por quantos anos |
| `Hazards[]` | os perigos (abaixo) |

**Qualidade** (0 a 1) = nível da civilização entre as que viajam × dias que teve ÷ `BuildDays`. Escolhe o ponto entre `Min` e `Max` das margens e da blindagem.

**Perigo**: `Id`, `Name`; quando acontece: `PerLy` + `PerYear` (a bordo), ou `NearStarLy` (em cada estrela da galáxia que passe a menos disso da
rota, mais forte quanto mais perto); `ByQuality`: quanto a melhor nave evita; `BySpeed`: o estrago cai com a energia do choque. O que faz: `Hull` e
`Health` (fração do inteiro), `Fuel` e `Support` (fração do que resta), `DelayDays`, `OffKm` (desce longe de onde mirava; fora do mapa, ninguém a vê).

## Como acaba
- **Chega**, com a saúde que sobrou: quem cai ferido entra no mundo com `Health` menor. O atraso adia a queda.
- **À deriva**: sem combustível para frear passa reto pelo destino. Achada ou reabastecida, freia, volta e chega anos depois.
- **Morre a bordo**: a saúde ou o suporte de vida acabou. **Desfaz-se**: o casco acabou.

Quem não chega não deixa sinal aqui: ninguém tinha como saber. Desviada para fora do mapa: `StrangerLost|far`, causado pelo fim do mundo de origem.

## Rotas de administrador (`X-Admin-Token`; sem ele, 403)
- `GET /admin/cosmos/voyages`: `{ timeMs, hazards[], voyages[] }`. Cada viagem: de onde, para onde, `departMs`, `plannedArriveMs`, `etaMs` (sem novos perigos;
  ausente = assim não chega), `status` (`underway`, `adrift`), `posLy`, `leftLy`, `velocityC`, `fuel` (em vezes o da viagem inteira), `hull`, `supportYears`,
  `health`, `chance` e `moments[]`, só com o que **já** aconteceu.
- `POST /admin/cosmos/voyages/{id}/orders` `{ kind, amount?, hazard?, x?, y? }` → `{ chanceBefore, voyage }`. Só com a viagem em curso; vai para a auditoria e o registro.

| `kind` | Efeito |
|---|---|
| `refuel` | completa o tanque com folga, ou soma `amount` |
| `repair` | casco inteiro e suporte de vida cheio |
| `fault` | o perigo `hazard` acontece agora |
| `divert` | desce na célula `x`, `y`; sem elas, longe do mapa |
| `ensure`, `prevent` | nada mais dá errado; ou o motor para e ninguém a acha. Vale a última |

`chance` = em quantos de 100 outros futuros ela chega: o sorteio do mundo já está feito, mas quem pergunta não o conhece.
A conta fica guardada até a viagem mudar: uma ordem, um acontecimento ou mais 1% do caminho.

## O que se vê daqui (#1181): `Craft.Glow`
Quem vive no mundo só pode saber da luz do motor que freia, e com o atraso dela. Sem o bloco, ninguém vê nada. `DryKg`, a massa sem combustível; `Share`, a parte da
potência do jato que vira luz; `BeamDeg`, a metade da abertura do facho; `Aids[]`, os observatórios: `LocationType` (tipo de local do cenário, com alguém
trabalhando nele) e a `Magnitude` mais fraca que mostra. A olho nu vale o `NakedEyeMagnitude` do céu.

`GET /cosmos/voyages`, para quem joga: `{ timeMs, lights: [{ id, posLy, toLy, magnitude, sinceMs, leftLy?, velocityC?, etaMs? }] }`. A olho nu só a **direção**
(`posLy` é um ponto a um ano-luz naquele rumo); os três últimos campos só com observatório. O `id` é opaco. Nunca diz de onde vem nem quem traz.
O `arrival` de `/cosmos/events`, com a hora, a origem e a causa, só sai **depois da queda**; antes, só com o token de administrador. `data.warningMs` = desde
quando a luz se viu a olho nu; ausente = só se viu caindo. Com o token, `/cosmos/voyages` diz também `underway`, quantas vêm.

## De onde vêm os números
- **Brilho**: potência do jato = empuxo × c × (γ−1) ÷ (γβ) da velocidade de escape; a luz junta-se para a frente com Doppler⁴ (Rybicki e Lightman, *Radiative
  Processes in Astrophysics*, 4.9); magnitude zero = 2,518×10⁻⁸ W/m² (UAI, resolução B2 de 2015). `Share` é ficção.
- **Combustível**: equação relativística do foguete (Ackeret, 1946): massa cheia ÷ vazia = exp(rapidez ÷ escape). A 1 g e 0,999 c, com escape de 1 c (fóton, o
  melhor possível), são ~2.000 kg por kg seco. Dobrar o tanque dá só ln 2 a mais de rapidez: metade do combustível só falta no fim da freada.
- **Radiação**: 0,66 Sv por ano, medido a caminho de Marte (Zeitlin e outros, *Science* 340, 2013). Fora do Sol é mais; é um campo do dado.
- **Saúde por Sv** (0,1) e **frequência dos perigos**: escolha de ficção. Não há medida: ninguém fez a viagem.
- **Estrelas perto da rota**: as da própria galáxia do mundo, as mesmas de `/cosmos/systems`.

## Medido
Com o dado do menu (`scenarios/cosmos/menu.json`), 256 viagens de até 500 anos-luz: 205 chegam (80%; 6 delas achadas à deriva), 23 se desfazem, 15 morrem
a bordo e 13 se perdem à deriva. Quem chega vem em média com 75% da saúde. Nas sementes 1 a 20 por 100 anos chegam 4 dos 6 que chegavam sem a nave, até três
meses mais tarde.
Custo de um ano da vila pequena: 101,3% do tempo e 101,2% da alocação do mesmo mundo sem o bloco. Calcular uma viagem leva ~2 ms, uma vez.

No menu, a luz de uma nave de 5 t aparece a olho nu cerca de um dia antes da queda (20 a 23 h em dez chegadas).

## Limites
- Nenhum mundo do menu tem observatório: lá só há o olho nu.
- O atraso é metade do ritmo até absorver o tempo perdido. A radiação é a mesma em todo o caminho; a blindagem não se gasta.
- Só quem foge (`Exodus`) viaja assim: as `Voyages` declaradas no cenário são eventos do céu, sem gente dentro.
