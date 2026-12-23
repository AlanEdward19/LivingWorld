# Incêndio: causa, propagação, combate e perdas (#210)

> Para humanos. Código: `Simulation/Fire/` (`Fires`, `FireSystem`, `FireSpread`, `FireCrew`, `FireCrowd`, `FireExit`, `FireLosses`, `FireHomes`, `Arson`, `FireWeather`) e
> `Domain/Fire/FireRules.cs`. Cliente: `render/fire_renderer.gd`. Dado: bloco opcional `Fire` do cenário; sem ele nada queima e o hash
> não muda. `"Fire": {"Enabled": true}` liga tudo com os números padrão.

## O ciclo
1. **Causa** (`Causes[]`: `{Id, Kind, Rate, HeatPm}`). O tipo diz quem sorteia: `hearth` (por casa habitada e ano, a qualquer hora do dia),
   `workshop` (por oficina aberta e ano), `lightning` (por km² e dia de tempestade), `arson` (por mágoa forte e ano; ele vai a pé
   até a porta, só acende se chegar, e responde por isso se for visto) e `external` (ninguém sorteia). Desastre, poder ou impacto acende por `Fires.Ignite(world, ctx, causa, célula)`:
   qualquer id declarado vale, o motor não conhece nome nenhum. Um pacote ([packs.md](packs.md)) soma causas por `Id`; se o cenário não
   declara `Causes` (usa as padrão), a lista do pacote toma o lugar delas.
2. **Queima**, a cada `StepMinutes`: cresce com o combustível (madeira, pedra, lavoura madura, mata) e a secura; come o que queima.
3. **Propagação**: chance por alvo perto, maior a favor do vento e no seco. O que já queimou não reacende no mesmo surto.
4. **Gente**: a fumaça acorda quem dorme no prédio, quem está dentro foge, quem vê grita e quem ouve levanta. Adultos saudáveis fazem a
   fila do balde do poço, da água encanada ou do estoque; sem água, abafam. Quem fica dentro do fogo forte se fere e pode morrer.
   `Brigade` chama os bombeiros. Quem apagou até a exaustão não é chamado de novo enquanto houver fogo aceso.
   **Ninguém atravessa parede:** a corrida vai de onde o corpo está até a porta, à soleira e à rua, contornando os prédios (`FireExit`).
   O cativo sai com os outros e o cativeiro acaba (`Crime/HeldBody`: a custódia da justiça entra no mesmo ponto).
5. **Perdas**: despensa, oficina e celeiro perdem na proporção do queimado, de décimo em décimo, com o fato `ResourceLost` na mesma hora (o
   grão em pé some sem o fato: ainda não é estoque). A partir de `RuinPm` ninguém mora nem é mandado para o prédio. A casa vira obra no mesmo
   lote, em nome do dono (um reparo já aberto nela dá lugar à obra), e a família vai para a de um parente ou vizinho; o que não é casa
   (igreja, hospedaria) fica em ruína até o conserto; a oficina produz menos até o conserto, feito por quem é dali ou por um
   vizinho. Fica luto e medo; o criminoso visto responde à justiça e ganha a mágoa da vítima.
6. **Volta** (`FireHomes`): aluguel e contas da casa param enquanto ela não existe. De pé outra vez, a família que ainda mora de favor volta,
   mesmo que quem a acolheu já tenha ido embora, e eles seguem de onde pararam.

## Tempo e custo
- Os passos são eventos agendados só enquanto há foco; sem fogo sobra uma conta por dia para sortear as causas. `MaxActive` é o teto.
- Tudo sai do sorteio semeado do mundo (`OneShot`), e o livro dos focos está no snapshot e no hash.
- Cada passo monta uma foto só (gente, prédios e lavouras por quadro de células) para todos os focos.

## Números e confiança
| Número | Valor | De onde vem | Confiança |
|---|---|---|---|
| Casa que pega fogo por ano (`hearth`) | 1% | escolhido: acima da cidade de hoje, por causa do fogo aberto dentro de casa | baixa |
| Oficina (`workshop`) | 1,5% | escolhido: forja e forno acesos o dia todo | baixa |
| Período moderno | 0,2% e 0,5% | escolhido: fogão fechado e fiação com proteção | baixa |
| Combustível da pedra | 55% da madeira | escolhido: a parede não queima; telhado, piso e móveis sim | baixa |
| Seco 1,5×, molhado 0,3× | — | calibrado pelo aceite: seco com vento espalha mais que úmido em ≥ 18 de 20 seeds | média |
| Balde de 10 L, corrida de 2,2 m/s | — | ordem de grandeza de uma pessoa carregada | média |

Nenhum destes números foi conferido em fonte histórica: são ponto de partida e ficam no dado, para trocar sem mexer no código.

## O que o cliente recebe
`livingState.fires` (e `fireUpserts`/`fireRemoved` no delta): o que queima, o retângulo, a força, quanto já foi, a causa e quantos apagam.
O estado do prédio leva `burntPm` até o conserto. Quem apaga vem com o corpo `firefighting` (pose `douse`) e quem foge, `fleeing`.
Chamas, fumaça e fuligem são três desenhos em lote com teto fixo, mais até três luzes; sem fogo nenhum nó existe.
