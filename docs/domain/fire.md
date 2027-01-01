# Incêndio: causa, propagação, combate e perdas (#210)

> Para humanos. Código: `Simulation/Fire/` (`Fires`, `FireSystem`, `FireSpread`, `FireCrew`, `FireCrowd`, `FireExit`, `FireLosses`, `FireBelongings`, `FireHomes`, `FireStation`, `Arson`, `FireWeather`) e
> `Domain/Fire/FireRules.cs`. Cliente: `render/fire_renderer.gd`. Dado: bloco opcional `Fire` do cenário; sem ele nada queima e o hash
> não muda. `"Fire": {"Enabled": true}` liga tudo com os números padrão.

## O ciclo
1. **Causa** (`Causes[]`: `{Id, Kind, Rate, HeatPm, Hours?, BelowC?}`). O tipo diz quem sorteia: `hearth` (o fogo de cozinhar: por casa e ano,
   nas `Hours` de cozinhar e só onde há alguém acordado para acendê-lo), `heating` (o fogo que aquece: de noite, com gente em casa e frio abaixo de
   `BelowC` lá fora), `lamp` (a candeia acesa na casa com alguém acordado, só com a regra da luz), `workshop` (por oficina aberta e ano), `lightning` (por km² e dia de tempestade), `arson` (por mágoa forte e ano; ele vai a
   pé até a porta e só acende se chegar) e `external` (ninguém sorteia). Desastre ou impacto acende por `Fires.Ignite(world, ctx, causa, célula)`:
   qualquer id declarado vale. Um pacote ([packs.md](packs.md)) soma causas por `Id`; se o cenário não declara `Causes`, a lista do pacote toma
   o lugar das padrão.
   **Dano que acende** (`Igniting[]`: `{Type, HeatPmPerDamage, Cause}`): todo golpe ou explosão de um tipo listado põe em chamas a casa, a
   lavoura ou a mata que atinge, com o dano × o combustível; o que já ardia arde mais. O padrão é só o tipo `calor`. Vale para qualquer poder,
   de qualquer pacote, sem nome no motor (`Fires.Spark`), e quem o lançou é o autor do fogo.
   **Com lenha e luz (#189)** só a casa que tem o fogo aceso corre o risco: a lareira que queimou lenha hoje, a cozinha com lenha, a candeia
   ardendo. Sem lenha não há faísca, e a casa fica fria.
2. **Queima**, a cada `StepMinutes`: cresce com o combustível (madeira, pedra, lavoura madura, mata) e a secura; come o que queima. A lenha guardada no prédio,
   na casa ou no depósito, alimenta o fogo (`Fuels.FirewoodPmPerUnit`, até `FirewoodMaxPm`), e queima com ele.
3. **Propagação**: chance por alvo perto, maior a favor do vento e no seco. De prédio a prédio, colados, o calor irradiado passa com qualquer
   vento (`RadiantCells`). Quem acode molha a parede do vizinho e apaga a fagulha (`GuardPerHand`). O que queimou não reacende no mesmo surto.
4. **Gente**: cada um acorda por si, num sorteio por passo: a fumaça e o barulho crescem com o calor, o grito de quem está de pé cai com a
   distância, e a criança dorme mais fundo. Quem está dentro foge, quem vê grita, quem ouve levanta. Adultos saudáveis fazem a fila do balde do
   poço (cabe pouca gente na beira), da água encanada ou do estoque; sem água, abafam. Quem fica no fogo forte se fere e pode morrer. `Brigade`
   chama os bombeiros: com `Station`, são os empregados de turno no quartel (`firefighters.json`), que saem de lá e só jogam água quando chegam (#748);
   cidade sem quartel depende dos vizinhos. **O jogador** entra na fila, enche e joga o balde e tira gente do fogo pelos mesmos caminhos (#746). A brasa e a telha que cai ferem quem apaga, e às vezes o telhado mata. O exausto, o preso pelo poder de alguém e quem está no ar não são chamados.
   **Quem mora ali e está longe** (na festa, no posto, na roça) sabe no tempo de alguém correr até ele (`RunMps`), larga o que faz e vem, mesmo com a
   fila do balde cheia. A festa marcada na casa que queimou cai, e o velório vai para o largo.
   **Quem não sai sozinho** (menor de 5 anos, caído, acamado, quem não acordou; `FireRescue`): um adulto de dentro vai até o quarto e o traz,
   mais devagar (`CarryMps`). Se não há, alguém da rua entra: a família sempre, o vizinho conforme a coragem e o tamanho do fogo, e pode se
   queimar. Um por viagem; acima de `RescueBelowPm` ninguém entra mais.
   **Preso e dono do corpo:** o preso não sai para pôr fogo nem para acudir; na cela em chamas ele só sai se alguém a abre, e volta para ela depois do fogo; o bebê que está lá sai com a mãe. O corpo
   que outro conduz obedece a quem o conduz. **Quem corre por poder** foge, acode e vai pôr fogo na velocidade dele (`HighSpeed.Dash`), com a fome e o fôlego que isso custa; com
   alguém no colo, no passo de todos.
   **Ninguém atravessa parede:** toda ida passa pela porta e contorna os prédios (`FireExit`), e na ladeira pesa a subida. O cativo sai com os
   outros e o cativeiro acaba. **A cerca não prende ninguém no fogo:** quem foge dele ou do vendaval, e quem acode, pula a cerca do quintal quando
   é mais curto que o portão (`Streets.FenceHopCells`, 4 células de esforço); a regra é a mesma para o jogador.
   Os móveis se contornam; se fecham a passagem, por cima deles. **Sem porta** (cômodo fechado por dentro) sai-se pela janela ou arrombando a parede, que custa tempo e saúde (`BreachSeconds`, `BreachHarm`; #1018).
   **Memória:** quem passou por isso guarda o lugar como perigo (`KnowledgeKind.Danger`) e, por meses, vai menos lá a passeio ou visita.
   **Homicídio:** quem morre num fogo posto (à mão ou por poder) é vítima de homicídio, e o caso aberto passa a sê-lo com a lista dos mortos.
5. **Perdas**: despensa, oficina e celeiro perdem na proporção do queimado, de décimo em décimo, com o fato `ResourceLost` na mesma hora (o
   grão em pé some sem o fato: ainda não é estoque). Móveis e peças feitas em casa se perdem na mesma parte, e a família depois repõe o que falta (#745). No modo construção (#1365), a casa em chamas ou interditada recusa obra, venda de móvel e desfazer, e o que foi feito antes do estrago já não se desfaz: devolver o dinheiro pagaria pelo que se perdeu. A partir de `RuinPm` ninguém mora nem é mandado para o prédio. Casa em chamas ou em ruína também não se vende nem se aluga, e quem estava nela sai. Vira obra no mesmo
   lote, paga pelo dono (o senhorio, com ou sem carreiras no cenário; se ele morre, o herdeiro assume, e sem herdeiro a casa é de quem mora nela), e a família vai para a de um parente ou vizinho que a queira,
   ou para um abrigo, ou para a rua ([shelter.md](shelter.md)); quem estava de favor ou de aluguel na casa sai com ela; o que não é casa
   (igreja, hospedaria) fica em ruína até o conserto; a oficina produz menos até o conserto, feito por quem é dali ou por um
   vizinho. Fica luto e medo; o criminoso visto responde à justiça e ganha a mágoa da vítima.
6. **Volta** (`FireHomes`): aluguel e contas da casa param enquanto ela não existe. De pé outra vez, a família que ainda mora de favor volta,
   mesmo que quem a acolheu já tenha ido embora, e eles seguem de onde pararam.

## Prédio perigoso, seja qual for a causa (#754)
`CityLayout.Streets.Unsafe` (`UnsafeBuildings`): a partir de `ClosedPm` de dano (vento, golpe, explosão) o prédio é interditado: a família vai para
onde vai quem o fogo desaloja, a oficina para, e os dois voltam quando o reparo pago acaba. Com 1000 ele desaba: fere quem está dentro pelos andares
(`HurtPerFloor`, ou a física do impacto), leva `LostPm` do que havia e a casa vira obra no mesmo lote. Se o dono é um personagem
jogado que recusa o conserto, o inquilino deixa de esperar e procura outra casa. Sem o bloco, tudo segue como antes.

## Tempo e custo
- Os passos são eventos agendados só enquanto há foco; sem fogo sobra uma conta por dia para sortear as causas. `MaxActive` é o teto.
- Tudo sai do sorteio semeado do mundo (`OneShot`), e o livro dos focos está no snapshot e no hash.
- Cada passo monta uma foto só (gente, prédios e lavouras por quadro de células) para todos os focos.

## Números e confiança
| Número | Valor | De onde vem | Confiança |
|---|---|---|---|
| Casa que pega fogo por ano | 0,7% (`hearth`) + 0,5% (`heating`) | escolhido: acima da cidade de hoje, por causa do fogo aberto dentro de casa; cai com casa vazia e noite quente | baixa |
| Oficina (`workshop`) | 1,5% | escolhido: forja e forno acesos o dia todo | baixa |
| Período moderno | 0,2%, 0,05% e 0,5% | escolhido: fogão fechado, aquecedor e fiação com proteção | baixa |
| Candeia (`lamp`) | 0,2% por casa e ano | escolhido: chama pequena, vigiada por quem está acordado | baixa |
| Combustível da pedra | 55% da madeira | escolhido: a parede não queima; telhado, piso e móveis sim | baixa |
| Seco 1,5×, molhado 0,3× | — | calibrado pelo aceite: seco com vento espalha mais que úmido em ≥ 18 de 20 seeds | média |
| Calor irradiado até 3 m; cada pessoa divide o risco por 1 + 0,5n | — | calibrado: 20 vilas × 10 anos: 94 focos, 24 propagados, 52 prédios perdidos, uma vila com 14 | média |
| Quem apaga se fere | 1% por passo no fogo pleno, 10 de saúde; 0,5% desses morrem | escolhido: raro, mas possível | baixa |
| Balde de 10 L, corrida de 2,2 m/s, 1,4 com alguém no colo | — | ordem de grandeza de uma pessoa carregada | média |

**Focos medidos** (20 vilas × 5 anos, por 1.000 casas e ano): com lenha e luz, 15,0 (cozinha 7,4, oficina 2,8, candeia 2,3, lareira 2,3), 3
passaram a outro prédio e 18 prédios se perderam; sem essa regra, com a lareira sempre acesa no frio, 13,9 (lareira 3,4), 30 e 39.

Nenhum destes números foi conferido em fonte histórica: são ponto de partida e ficam no dado, para trocar sem mexer no código.

## O que o cliente recebe
`livingState.fires` (e `fireUpserts`/`fireRemoved` no delta): o que queima, o retângulo, a força, quanto já foi, a causa e quantos apagam.
O estado do prédio leva `burntPm` até o conserto. Quem apaga vem com o corpo `firefighting` (pose `douse`) e quem foge, `fleeing`.
Chamas, fumaça e fuligem são desenhos em lote com teto fixo, mais até três luzes; sem fogo nenhum nó existe.

## Por dentro da casa e no ouvido (#869)
- **Onde começou** (`fires[].seat`: andar e célula; opcional): o motor tira da causa, da mobília e da planta (`FireSeat`). Cozinha: a peça em
  que se prepara comida; aquecimento: o quarto; oficina: o cômodo de trabalho; criminoso: a porta; de fora (raio, vizinho, poder): sob o telhado.
- **Casa aberta** (`house_fire.gd`, telhado cortado ou 1ª pessoa): o fogo anda de célula em célula pela planta do motor, só por porta e escada; o
  que já queimou fica preto. A fumaça enche cada cômodo do forro para baixo e chega ao vizinho pela porta. Chama e fumaça não passam da parede,
  e não nasce chama em cima de quem está ali. Só o andar à vista é desenhado. O fogo de fora dessa casa some enquanto ela está aberta.
- **Da rua**: as janelas do andar que arde acendem e clareiam o chão em frente, mais de noite.
- **Som** (`fire_sound.gd`): ronco e estalos dos três focos que mais se ouvem. Longe sobra o ronco; cada parede abafa mais o estalo.
- **No colo**: quem é tirado do fogo vai nos braços de quem o leva (corpos `carrying` e `carried`).
- **Teto**: por dentro, três lotes e uma luz com sombra (72 chamas, 32 caixas de fumaça, 64 marcas); da rua, um lote a mais (96 janelas e
  manchas); no som, seis vozes. Sem fogo não há nó, voz nem conta por quadro.
