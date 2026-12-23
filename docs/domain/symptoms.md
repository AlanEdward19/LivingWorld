# Sintomas no corpo e desmaio (#320, ADR-0056)

> Para humanos. Código: `BodySymptoms`, `Fainting`, `SymptomLoader` (Simulation/Objects), `Symptoms.cs` (Domain/Objects).
> Dado: bloco `Symptoms` de `scenarios/catalog/home-life.json`. Sem o bloco nada roda (o mundo segue byte a byte).

## O que é
O corpo do sandbox tinha só barras. Agora ele **sente**: náusea, febre, tontura, dor e fraqueza, cada uma com
intensidade 0–100 e curva no tempo. A mesma regra vale para o corpo do jogador e para o NPC.

## De onde vem a intensidade
- **Causa do corpo de agora** (`causes[]` com `need` e `below`): abaixo da linha, o sintoma cresce até o pico em 0.
  `peak × (below − valor) / below`. Lida da necessidade preguiçosa, sem estado e sem nada por tick.
  Hoje: desidratação (sede < 12), inanição (fome < 8), exaustão (sono < 6). A exaustão sozinha não passa da
  linha do desmaio (falta de sono dá cochilo, não síncope); somada à sede ou à fome, passa. Só a febre faz faltar
  ao turno: a fraqueza da fome se resolve comendo, não avisando o trabalho.
- **Episódio** (`causes[]` sem `need`: `riseMin`, `holdMin`, `fallMin`): sobe linear, fica no pico, desce.
  Guardado em `Npc.Symptoms` (nulo quando vazio). O desmaio começa o `after-faint` (acordar tonto).
- A intensidade final é a soma das causas, limitada a 100 (pico negativo alivia: `vomit-relief` tira náusea).

## Gatilhos do mundo (#320, `SymptomCauses`)
Cada bloco abaixo só roda se estiver no dado; todos começam um episódio pela mesma porta `Start`.
- **Calor** (`heat`): sensação térmica do clima na célula (`WeatherNow.ApparentC`); sob teto, a da soleira da casa menos `indoorDropC`, igual em todo cômodo (#341).
  Acima de `restAboveC` (parado) ou `exertAboveC` (trabalhando/andando) sorteia por hora
  `perHour × min(1, excesso/spanC)`, dobrado com sede < `thirstBelow`. Episódio `heat`: fraqueza, tontura,
  coração acelerado, dor de cabeça (pode somar ao desmaio).
- **Esforço** (`effort`): `afterHours` por ação (`Work` 5 h sem pausa, `Travel` 1,5 h). A pausa do turno
  (`CareerWork.RestedAtMs`) zera a conta. Episódio `exertion`: dor e fraqueza.
- **Susto** (`fright`): barulho recebido ≥ `noiseDb` (`Noise.Emit`) ou ver alguém desmaiar no mesmo prédio e andar.
  Chance `chance + stabilityWeight × (50 − estabilidade)/50`. Episódio `fright`: coração acelerado, tontura.

## Chamar ajuda (`help`, `CallingHelp`)
- Mal-estar ≥ `unwellAbove` (o sintoma mais forte): a cada `everyH` alguém do prédio (casa primeiro, visita também)
  vem ver, fica `checkMin` minutos ao lado (`aid`) e avisa `help-checked`.
- Grave (≥ `callAbove`, desmaio repetido ou nota acima do desmaio): quem acudiu (ou a própria pessoa, sozinha)
  chama o posto: `help-called` e a ida ao médico da #321 (`Illness.SeeDoctor`, urgente: larga o turno).
  Posto fechado: `help-closed` e tenta de novo na próxima hora enquanto for grave.
- O jogador desmaiado ou mal é acudido do mesmo jeito; o corpo do jogador com ordem não é puxado a ajudar.
- Em perigo (saúde ≤ `EndangeredHealth`, #487): conta como o pior mal (100): vem ver e liga; com a ligação esperando o posto
  (`CallMs`), ninguém liga de novo. Com `help` no dado, a percepção não foge de quem está em perigo no mesmo prédio e andar.

## O que muda na decisão (`defs[]`)
| Campo | Efeito | Onde |
|---|---|---|
| `refuse {necessidade: n}` | recusa o uso que sobe a necessidade (náusea ≥ 40 → não come; ordem do jogador recebe 409 com o motivo) | `ObjectUsage.Begin`, `BodySymptoms.Constrain` |
| `restAbove` | deitar: a escolha da hora vira `Sleep` (só comer e dormir passam) | `Constrain`, `CriticalNeeds.OnWake` |
| `skipShiftAbove` | avisa o trabalho e não vai (`sick-call`, sem contar falta) | `CareerWork.CallInSick` |
| `walkLoss` | anda mais devagar (fator mínimo 0,3) | `PlayerCommands.PaceMs` |
| `workLoss` | rende menos no turno (fator mínimo 0,1) | `CareerWork.Performance` |

Os momentos de humor podem ler sintoma (`moods.json`, gatilho `state` com `symptom`): febril, enjoado, dolorido, tonto.

## Desmaio (`faint`)
- Nota de risco = Σ peso × intensidade (`from`: tontura 1, fraqueza 0,5). Até `above` (60) nada é sorteado.
- Acima da linha: **um sorteio por hora** (`OneShot("faint-{id}-{hora}")`, chance `perHour × (nota − above)/(100 − above)`).
  Sorteado, cai num instante da hora (evento `fa`), que recheca: quem bebeu água nesse meio-tempo não cai.
- Quem pode cair: vivo, acordado, em casa ou na rua do mapa (não no trabalho fora, não em visita), sem já estar caído/acudindo.
- Quem vê o desmaio pode se assustar (`fright`).
- O corpo larga tudo e cai onde está: tarefa `faint` (não é dormir), `downMin` [1, 4] minutos. Acorda pelo evento `fw`, tonto.
- **Quem acode**: todo corpo vivo, acordado e livre (morador ou visita) no **mesmo prédio e andar** larga o que fazia, vai até o lado
  (`PlaceBeside`) e fica em `aid` até `aidMin` depois do acordar (evento `fh`). Na rua ninguém da casa vê.
  O corpo do jogador com ordem não é puxado: ele vê o aviso e decide.
- Avisos no livro da casa: `fainted`, `aided`, `fainted-again` (≥ `repeatCount` em `repeatHours`: "precisa ver um médico").

## Para o cliente (contrato)
- `InteriorOccupant.body`: `{state: fainted|aiding, label, pose: fallen|kneel, with}` (nulo fora disso).
- `InteriorOccupant.symptoms`: `[{id, name, intensity}]` (nulo se nenhum).
- `BusyView` do corpo: `use` `faint`/`aid`/`retch` (vomitando na rua), `label`, `phase` `do`, `pose`, `with`.
  Interromper o desmaio: 409 "desacordado".
- Ficha do NPC (`NpcInspectionDto`, aditivo): `symptoms` `[{id, name, intensity}]` e `illness`
  `{profile, name, onsetMs, contagious, sawDoctor, sickNoteUntilMs}` (nulos quando não há; a doença só do sintoma em diante).

## Ganchos
`BodySymptoms.Start(world, npc, causa, ms)` é a porta da doença (#321), da comida estragada (#322) e da gravidez (#323):
cada uma declara a sua causa de episódio no dado e a começa. A #322 usa `food-poisoning` e liga o vômito
(`vomit`: náusea > 60 sorteia por hora ir ao vaso, uso oculto `vomit`) — ver [food-spoilage.md](food-spoilage.md).
A #321 declara uma causa por doença (`ill-cold`, `ill-flu`…) e o alívio do remédio (`ill-relief`, picos negativos) —
ver [illness.md](illness.md); `BodySymptoms.Reshape` encurta o episódio (o tratamento do médico).

## A gravidez no corpo (#323, AD-329)
O bloco `Pregnancy` soma ao sintoma, sem estado, o mal da semana da gestação (`PregnancyBody.Peak`): o enjoo do
1º trimestre (mais forte ao acordar, pior com o cheiro do fogão, força do dia sorteada pela semente) e a dor nas
costas do 3º. A recusa da comida e o vômito são a regra de sempre daqui. Fatores mudam a bexiga, o sono e a fome de
vigília, o passo e o descanso da noite; perto do parto, a licença (`CareerWork.CallInSick`); nas semanas do dado, o
pré-natal no posto (`Illness.Prenatal`); o parceiro cozinha para ela e fica com os afazeres (cláusula `spared`).
Parada com a dor acima da linha, o cliente desenha `backache`.

## Números (14 dias, sandbox do casal, sementes 275/11/280)
Antes e depois iguais em clima ameno: 0,43/0,14/0,00 episódios por pessoa, 0 desmaios, 0 faltas novas, saúde mínima 84.
Os gatilhos só disparam onde devem (verão de 33 °C: ≥ 2 episódios de calor em 3 dias; turno sem pausa: exaustão).

## Pendências
- Não há objeto de resfriamento (ventilador) no catálogo: "dentro sem resfriar" é só a sombra (`indoorDropC`).
- Queda própria (tropeço) não existe no motor; o susto da queda é o de ver alguém cair/desmaiar.
- Desejos de comida da gestante (comida específica, o parceiro sai para comprar) esperam variedade de comida: #420.
