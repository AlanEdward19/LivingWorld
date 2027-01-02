# Poderes em tempo real — formas, energia, movimento, combate e origem

O que um descritor pode declarar além de [powers.md](powers.md). Tudo é opcional, por token, igual para jogador e NPC; decisão em
[ADR-0073](../adr/ADR-0073-formas-energia-e-combate-em-tempo-real.md). Campo desconhecido ou fora da faixa recusa o cenário citando o campo.

## No descritor

| Bloco | Campos |
|---|---|
| `Energy` | `Max`, `Start` (0–1), `Regen[]` (`base`, `rest`, `sun`, `food` ou `training`, `:<por hora>`), `ChargePerSecond`, `MasteryPerUse`, `MasteryPerChargeSecond`, `MasteryScale`, `WeakBelow`, `Sun` ([power-sun.md](power-sun.md)), `Breath` ([speed-limits.md](speed-limits.md)). Sem `ChargePerSecond`, o corpo não concentra energia por vontade |
| `Forms[]` | `Id`, `Effects[]` (só contínuos), `Powers[]`, `Costs[]`, `Learn[]`, `Loss[]`, `DrainPerSecond`, `DurationMs`, `CooldownMs`, `Scale`, `EnergyFactor`, `EffectId`, `Name` |
| `Cast` | `EffectId` (o id do bloco de apresentação), `WindupMs`, `DurationMs`, `CooldownMs` |

- `Name` (no poder e na forma) é o nome que a tela mostra; ausente, o cliente usa o id.
- **Domínio**: ensina o uso que gasta a reserva (`energy.spend`, ou o ar pago por segundo), mesmo que ela seja de outro poder (vale o `MasteryPerUse` do poder usado; sem ele, o da reserva); estar ligado não ensina.
  Quem perde o último poder guarda o domínio e as formas, e os retoma com o próximo (#825).
- `Learn`: `contact:<forma>`, `training:<domínio>`, `emotion:<emoção>:<1-100>`; vazio = já sabe. Treino e emoção ensinam no instante em que passam
  do limite (também no meio da carga); o contato é conferido de hora em hora.
- `Loss`: `<atributo>:<abaixo de>`, `asleep`, `emotion:<emoção>:<1-100>`, `weakness`.
- A troca de forma guarda a quantidade de energia, não a fração; o que não cabe na reserva nova se perde. `rest`, `sun` e `food` rendem só no trecho em que valem.
- Custo de energia: `energy.spend:<n>`; efeito que devolve: `energy.restore:<n>`.

## Movimento e combate

| Token | O que faz |
|---|---|
| `movement.ascend:<m>:<m/s>[:<energia/s>[:<ponta m/s>]]` | voa a uma altura; passa por cima do que é mais baixo; pousa em chão seguro |
| `movement.leap:<alcance>:<ápice>` · `movement.glide:<m à frente por m de altura>:<m/s>` | salto em arco; o prédio mais alto que o arco o barra · de um telhado ou parede, desce longe (#1504); do chão não sai |
| `movement.tether:<alcance>:<altura mín.>:<m/s>` | balanço preso à borda de um prédio alto que alcance o corpo e o alvo, sem o fio cortar prédio algum |
| `movement.climb:<m/s>[:<energia/s>]` | gruda na parede ao lado e sobe por fora, até `z` ou até ficar de pé no telhado; também pousa em telhado |
| `movement.sprint:<m/s>[:<energia/s>]`, `time.scale:<m/s>:<%>`, `time.focus:<%>[:<energia/s>]` (câmera lenta por vontade, [power-elements.md](power-elements.md)), `movement.trail:<id>` | corrida longa, também nas viagens do NPC; o mundo devagar para quem corre; a aparência da corrida ([impact-and-speed](impact-and-speed.md)) |
| `combat.projectile:<tipo>:<m/s>:<alcance>:<dano>` | voa até o alvo; sair do caminho é esquiva |
| `combat.beam:<tipo>:<alcance>:<dano>` · `combat.burst:<tipo>:<raio>:<alcance>:<dano>` | feixe na hora · área em volta do ponto |
| `combat.grab:<alcance>:<ms>` | prende: não anda, não salta, não viaja |
| `combat.resist:<tipo ou all>:<%>` | segura parte do dano (o soco é `impact`) |
| `combat.weak:<tipo ou all>:<%>` | aquele dano fere tanto por cento a mais; numa forma, vem e vai com ela |
| `combat.danger-sense:<m>` | acordado, sente o ataque e já se esquiva |
| `perception.see-through:<m>` | vê através de parede até essa distância: reage ao poder, é olhar de que o portador se esconde e testemunha o crime |

- O projétil para no primeiro corpo ou parede do caminho. A parede também abriga da área e do dano direto.
- Dentro do prédio (#722) valem a parede do cômodo, a porta fechada e a laje; a porta aberta deixa passar. A janela conta como parede: o motor não tem janela que abre. A altura do disparo conta o andar.
- Quem é teleportado, ou passa por um portal, chega de pé no chão do destino: o cômodo, o telhado, o salto e a viagem em curso ficam para trás.
  O dano continua do prédio inteiro (`damagePm`), não por cômodo.
- `combat.strike`, `npc.health:-n` e `transfer.*:from-target` pedem o alcance do braço (2,2 m por padrão) e linha de visão.
- Todo dano dá guarda a quem é atingido, mágoa, caso com testemunha e, se matar, homicídio.
- O prédio ferido perde milésimos; o conserto entra nas obras de sempre, com hora, material e salário pagos. É crime de dano contra o dono, no
  valor do reparo, que a condenação devolve.
- **Parede e telhado** (#825): sem `z` (ou com `z` do alto da parede para cima) vai ao telhado; na parede, novo uso muda a altura e sem `z` desce. No
  telhado o corpo anda até a beira, não gasta energia e dali desce, salta ou voa. Sem energia, escorrega; sem o poder, cai na rua; enfraquecido no telhado, cai quando a hora vira. O NPC foge
  pela parede e desce quando a hora vira.
- Dormir ou ser preso durante `WindupMs` perde o golpe; depois de solto, ele chega mesmo que o autor morra.
- **Defesa é por par**: quem ataca primeiro (vale a saída do disparo; o ladrão pego no ato também) começou, e por 60 s (ou `DefenseSeconds`) devolver nele não abre caso, mesmo com vários
  atacando. Quem começou não se defende de quem devolveu, e ninguém o acode.
- **Onde se pousa** (#1019): chão aberto, seco e de onde se vai a pé para longe pela regra do passo do corpo (a água se vadeia; vão fechado entre
  paredes não tem saída). Quem cai vai à célula assim mais perto, até 64 células, em arco se couber; sem nenhuma, ao chão aberto mais perto. O salto e a teia
  param antes da água e do vão, ou são recusados com o motivo; quem voa por cima deles não desce até o chão, e quem já desce não passa para cima deles.
  Quem escala desce para a água se quiser, mas não para um vão se outra beira do telhado dá para a rua.
- **As mãos alcançam em três dimensões** (`HandReach`): do ar ou do telhado, nada de 2,2 m para baixo se toca, fala ou furta, nem o contrário; porta, escada e objeto pedem os pés no chão.
- Preso, ferido ou tomado pelo jogador no alto de uma viagem voando, o corpo cai dali até a rua, nunca para dentro da casa de baixo.

## O NPC e a cidade

- **Usa** no revide e **protege** quem ele preza (vínculo, altruísmo, coragem); prende em vez de ferir se é gentil; não explode perto de gente.
- **Foge** por salto, teia, voo ou parede; no ócio, recarrega.
- **Esconde** onde a cultura reage mal, pela má fama e pela cautela; ferido demais ou sem ninguém olhando, usa.
- A reação é a regra cultural com `Reaction`: `fear`, `awe` ou `hostility`, `:<1-100>`. Quem vê sente medo ou alegria, ganha ou perde
  confiança, guarda mágoa; a hostilidade vira má fama. Uma vez por dia por pessoa. Sem `Reaction`, só o registro.
- `Extraordinary.Conduct {SightM, DefenseSeconds, SeenStrikes}` (#825, tudo opcional): até onde se vê um poder (ausente, 20 células); o prazo da
  defesa; e, com `SeenStrikes: true`, todo mundo que vê o autor pode testemunhar o crime cometido com poder, não só quem está na célula da vítima.

## Origem (`Extraordinary.Origins`)

- `Environment {GravityG, Star}` (omitido = o planeta do cosmo) e o token herdável `body.native:<g>:<estrela>`: a diferença dá ou tira força, rapidez e energia do sol.
- `Emitters[] {Id, Type, Source, RadiusM, DosePerHour}`, com `Source` = `resource:<id>`, `place:<x>:<y>`, `near:town:<n>`, `animal:<espécie>`
  `artifact:<id>` ou `sky:<eclipse, storm, comet, shower ou supernova>` (#1012: sem `RadiusM`; só enquanto o evento dura, em quem está ao ar livre). `near:town:<n>` é a `n` células do centro da cidade, em qualquer mapa; o rumo sai do `Id`.
  Perto do tipo que está em `IntrinsicVulnerabilities`, nenhum poder do portador age e a forma com `weakness` cai; o efeito próprio de cada tipo: [power-weakness.md](power-weakness.md). O que usar um poder cobra do corpo (`Toll`): [power-toll.md](power-toll.md).
- `Exposures[] {Type, Threshold, Powers[], HealthPerDose, DecayPerDay}`: a dose de qualquer pessoa, pesada pelo gene dela; com `Sickness`, adoece: [power-sickness.md](power-sickness.md).
- `Artifacts[] {Id, Parts[], Powers[], Bond, Keeps, LifeHours, WearHoursPerUse, Value, At}`: peça comum, com casa dona, desgaste, queda com o
  morto, achado e furto. `Bond` = `touch`, `hours:<n>` ou `genotype`. `At` é `{X, Y}` ou `near:town:<n>` (chão aberto);
  sem ele, começa na casa mais antiga. Vai com quem o porta quando muda de casa; dois que dão o mesmo poder o mantêm até o último sair.
- O que não começa no mundo, e chega por uma cadeia de causas (`Arrival`, `Biology`, `Training`): [power-arrivals.md](power-arrivals.md).
- **Na criação do mundo** (#825) o objeto já está no lugar e com quem o porta, e `AuthoredHouseholds[].Members[].Powers: ["<id>"]` dá à pessoa os
  poderes que ela já tinha: somam-se aos dos genes e não passam aos filhos por si (só a genética do poder passa).

## Jogador e cliente

Sair do jogo no meio de um poder para tudo do personagem próprio: energia, forma, recarga, salto e dose seguem de onde estavam na volta
(`PowerAbsence`). A carga acaba, o golpe em preparo se perde, e quem voltaria dentro de algo erguido nesse meio-tempo cai até a rua. O objeto que
dá poder sai do mundo com ele: não se solta, não se larga, não passa a outro nem envelhece, até a volta ou até ele ser dado por morto.
Quem parte para outro universo desce antes até a rua (`PowerMobility.StepDown`): do telhado, do ar ou do meio de uma viagem voando. Na volta (#984) ele
está na rua que deixou, ou no chão seguro mais perto se algo se ergueu ali ou a cercou, ou se é água; quem saiu de dentro de casa volta para dentro dela.

`aloft` em `use` só vale para quem já voa pelo poder; sem `z`, fica na altura de agora. `GET /players/{id}/powers` (`charges`: sabe concentrar energia; `breath`: o fôlego, de 0 a 1; `sun`: [power-sun.md](power-sun.md); `weakened`, só enquanto algo o enfraquece: `strength` de 0 a 100, e `type` e `name` (o nome de tela) se ele já descobriu o que é; cada poder traz `name`, `aim`, `rangeM`, `radiusM` da explosão, `maxHeightM` do voo, `needsTarget` e `manner` (`hold` age enquanto se segura, `charge` carrega; ausente = um toque); a forma, `name`; `price` e `harms`: o preço no corpo); `POST …/powers/use {powerId, npcId?, x?, y?, z?, seenDeathPercent?, held?}` (`held`: verdadeiro repete o uso enquanto se segura, falso ao soltar, #1452), `…/charge {on}`, `…/form {formId?, seenDeathPercent?}`. A pessoa projetada traz
`power {manifested, formId, charge, energy, energyMax, casts[], air?}`; o prédio ferido, `damagePm`.
`air.kind` é `flight`, `leap`, `tether`, `climb` (na parede: `anchorBuildingId` e o ponto `anchor`) ou `roof` (de pé no telhado; `height` é a do alto da
parede); o arco que pousa num telhado traz `toHeight`.

Um uso que dispara traz em `casts[]` o `releaseMs` (sai do corpo), o `hitMs` e o `hitAt {x, y, h}` (células e metros): o instante e o ponto em que o
dano e o crime acontecem, na parede, no corpo ou no chão. No preparo é o que se espera; ao sair, vale a mira daquela hora; se alguém deixa o
caminho, segue até o próximo ponto; golpe perdido no preparo some de `casts`.
