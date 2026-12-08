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
- A intensidade final é a soma das causas, limitada a 100.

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
- O corpo larga tudo e cai onde está: tarefa `faint` (não é dormir), `downMin` [1, 4] minutos. Acorda pelo evento `fw`, tonto.
- **Quem acode**: todo corpo vivo, acordado e livre no **mesmo prédio e andar** larga o que fazia, vai até o lado
  (`PlaceBeside`) e fica em `aid` até `aidMin` depois do acordar (evento `fh`). Na rua ninguém da casa vê.
  O corpo do jogador com ordem não é puxado: ele vê o aviso e decide.
- Avisos no livro da casa: `fainted`, `aided`, `fainted-again` (≥ `repeatCount` em `repeatHours`: "precisa ver um médico").

## Para o cliente (contrato)
- `InteriorOccupant.body`: `{state: fainted|aiding, label, pose: fallen|kneel, with}` (nulo fora disso).
- `InteriorOccupant.symptoms`: `[{id, name, intensity}]` (nulo se nenhum).
- `BusyView` do corpo: `use` `faint`/`aid`, `label`, `phase` `do`, `pose`, `with`. Interromper o desmaio: 409 "desacordado".

## Ganchos
`BodySymptoms.Start(world, npc, causa, ms)` é a porta da doença (#321), da comida estragada (#322) e da gravidez (#323):
cada uma declara a sua causa de episódio no dado e a começa. A #322 usa `food-poisoning` e liga o vômito
(`vomit`: náusea > 60 sorteia por hora ir ao vaso, uso oculto `vomit`) — ver [food-spoilage.md](food-spoilage.md).
A #321 declara uma causa por doença (`ill-cold`, `ill-flu`…) e o alívio do remédio (`ill-relief`, picos negativos) —
ver [illness.md](illness.md); `BodySymptoms.Reshape` encurta o episódio (o tratamento do médico).

## Pendências
- O desmaio repetido leva ao médico (posto fora do mapa, #321).
- Calor e esforço não têm gancho no motor do sandbox: sem causa ligada.
- A ficha (NpcInspection) ainda não mostra os sintomas; o cliente lê pelo `InteriorProjector`.
