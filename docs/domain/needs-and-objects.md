# Necessidades e objetos da casa como dado (#255, S2 do sandbox #246)

Higiene, diversão e bexiga, o chuveiro, o vaso, a TV: **nada disto está no código**. O motor só conhece mecanismos genéricos (necessidade com
taxa e limites, objeto com usos, ação que dura, fila); o que cada coisa é vem do cenário. Decisão: AD-220. Sandbox: [sandbox.md](sandbox.md).

## Catálogo padrão e extensão
- `scenarios/catalog/default-objects.json` é o catálogo padrão (mesa, cama, bigorna, comida, água, cômodos...), **embutido e lido em tempo de execução**
  (`HomeLifeLoader.Embedded`); `DefaultObjects.AddTo` só o junta ao período. O hash do mundo grande não mudou.
- `CatalogExtends: ["home-life"]` no período junta `scenarios/catalog/home-life.json` (necessidades novas + móveis com usos). O que o cenário já declara
  vence por id (objeto, mobília por tipo de prédio, cômodo, necessidade); o resto do catálogo entra no fim.

## Necessidades (`Needs` no cenário)
`{id, name, start, decayPerHour, urgentBelow, color?, alert?, effects?:[{below, target, perHour}]}`.
- Vivem em `Npc.ExtraNeeds` (`LazyNeed`: nada escrito por tick; nulo e fora do hash sem catálogo). `HomeLife.Seed` as dá ao nascer, à chegada e ao semear.
- `effects` usa só alvos genéricos: `health` (saúde por hora), `sickness` (#1150: abre o risco de adoecer do `neglect` de [illness](illness.md); sem `perHour`), `social` (a solidão cresce mais rápido) e `bond` (cada conversa de quem está abaixo do limite
  piora o laço de quem ouve: `HomeLife.BondPenalty`, hoje em `PlayerInteractions.Talk`). `HomeLife.Hourly` roda no `NeedsDecaySystem` só para quem tem extras.
- **As quatro de sempre** (fome, sede, sono, social) são entradas do mesmo bloco (#258): `{id: hunger|thirst|sleep|social, decayPerHour, variation?: {jitter}, startCurve?}`, mais `mealDeficit`, `survivalHours` e `sleepFactor` (fome), `sleepFactor` (sede), `recoverPerHour` e
  `nightHours` (sono). `BuiltinNeeds` as leva aos campos de raiz (`HungerDecayPerHour`...), que continuam valendo: o cenário usa uma forma ou outra, com o mesmo hash. O nível vive em `Npc.*Need`; a linha de urgência é uma só, `UrgencyThreshold`. Os usos agem nelas pelo id; a ficha traz todas (`NpcInspectionDto.CatalogNeeds`, `NeedHint`).

## Objetos (`uses` no descritor)
`{id, name, durationMin, effects:[{need, perHour}], consumes?:[{resource, quantity}], produces?:[{resource, quantity}], toggle?, pose?, poseFallback?, slot?:[x,z], facing?, action?, untilFull?, occupies?, sleeps?, resumes?, place?:{keep, price, below}}`
e `rooms?:[tipo]` no objeto (o chuveiro no banheiro). Pose nova é só um nome: sem animação própria o cliente usa `poseFallback` (o rig não muda).
`action` delega à ação do motor (dormir): o corpo chega ao lugar e `PlayerCommands.Act` assume. `untilFull` encerra quando a necessidade enche. `resumes` (#407, AD-324): o que o uso gasta já está na mão (o prato, o copo); a campainha ou a necessidade crítica o pausa e a pessoa volta ao resto (`QueuedUse.LeftMs`), sem servir de novo.
**Onde se dorme** (#314, AD-260, `SleepPlace`): quem o motor põe para dormir em casa deita na peça de dormir, não na célula do último uso: a cama com lugar (`sleeps`: a de casal leva 2; sem o campo, o uso com `action` dormir leva 1), senão a peça de cochilar (`sleeps` no sofá e na poltrona). Quem o sono abaixo de `NeedCritical.below.sleep` pega sentado nela fica (o cliente recebe `usingObject`/`usingUse` do assento: sentado). A ocupação horária e a mobília que muda (`HomeCommands.Apply`) reacomodam. `place` (#1371): em lugar que não é casa, o uso gasta o estoque do lugar e qualquer um de dentro pode usá-lo ([power-arcana.md](power-arcana.md)).

## Usar um objeto (`ObjectUsage`)
1. **Valida**: peça com lugar na planta, mesmo andar, livre (`occupies`), despensa tem o que gasta. Recusa é 409 e o mundo não muda.
2. **O corpo anda até o lugar**: busca em largura pela regra do chão do passo (`PlayerGround.TerrainRefusal`: parede em aresta, porta, canto), do centro de uma
   aresta ao da seguinte, na velocidade do corpo (`PlayerWalk.Approach`); `BodyTask{Use, Building, Piece, Doing:false}`. A ação só começa no lugar.
   Sem tempo fino, ou NPC que ninguém conduz, o corpo chega na hora.
3. **A ação dura** o que o catálogo diz; `BodyTaskSystem` agenda fatias (`15 s`–`5 min`) e cada uma soma `perHour × horas` às necessidades. Interromper (Espaço, WASD ou
   `POST .../interrupt`) mantém o que já subiu.
4. **Fila** (`Npc.UseQueue`, até 4, no snapshot): `interact {kind:object, verb:"queue:<uso>"}`; `{kind:queue, id:N, verb:cancel}` tira a N. A próxima começa ao fim da atual.
5. **Quem ninguém conduz** (`ObjectUsage.TryCare`, na decisão): à toa em casa, antes de passear ou de dormir, escolhe a necessidade do catálogo mais abaixo do limite e o uso que
   mais a sobe de uma vez (taxa × duração, até encher). A decisão da hora não o tira do uso; o fim do uso e o cruzamento do limite o acordam (`HomeLife.NextWakeMs`).

## Contrato (só aditivo)
Oferta `object`: `uses:[{id,name,minutes,need,busy}]`, verbos `use:<id>`. Pose: `busy.{use,label,phase(walk|do),pose,slotFx,slotFy,facing}` e `queue:[{use,label,object}]`.
Ficha: `catalogNeeds:[{id,name,value,urgent,color}]`, `needHint:{need,alert,object,use}`. Interior: `usingUse` no ocupante. Descritor: `uses`, `rooms`; catálogo: `Needs`.

## Cliente
`player_frame.gd`: uma barra por necessidade do catálogo (a mais urgente com seta), a dica ("Você está com a bexiga cheia → Vaso"), a fila (o ✕ na janela da pessoa tira) e a roda com **um item
por objeto** (usos num submenu) e páginas (`Mais ▸`). `body_busy.gd`: "Indo: Tomar banho…" e a barra do progresso; a pose do catálogo escolhe o gesto que já existe.
Passos de captura: `useverb:Objeto|Uso`, `needs`, `needslog:S`, `waituse:S`, `cancelq:N`, `sleepfast`, `theother`.

## #260: leitura das barras, luz e fim do uso
`needRates` (ficha, só com catálogo de necessidades): pontos por hora de cada necessidade agora, `-queda + o que o uso em curso entrega` (`HomeLife.Rates`); o cliente desenha número, ícone
(`icon` da necessidade, `NeedIcon`) e seta de tendência (subindo/caindo, rápido). Objeto com `light` `{color,rangeM,energy,heightM}` (`ObjectLight`) dá luz; ligar e desligar é o `toggle` (#258, abaixo).
Aviso de fim: "Terminou: Tomar banho · Higiene 92%" (a necessidade que o uso mais sobe, da oferta `need`).

## #258: refeição, luz e casa mantida
`produces` põe na despensa o que o uso faz, só no fim natural (o fogão: 2 comida viram 2 refeição; interromper perde). `toggle` `light:on|light:off` liga ou desliga a luz do objeto
(`world.Lights`, `LightLedger`, canônico só se alguma está ligada; a oferta esconde o que não muda nada); o interior traz `lit` por peça e o delta `lights`. `HomeTending`: o NPC liga a luz do
cômodo ao escurecer, apaga de dia, ao dormir e ao sair, e cozinha antes de comer sem urgência. Ver [sandbox.md](sandbox.md).

## Fora desta fatia
Entrega por telefone de móvel; animações próprias (#254).

## #261: cada um a seu modo e rotina que não para
`NeedDef.variation {jitter, traits:{traço:peso}}`: o nível de partida varia até `jitter` pontos (sorteio semeado do mundo por pessoa) e a taxa de queda é `decayPerHour × (1 + Σ peso × (traço−50)/50)` (0,5 a 1,5). `NeedStartJitter {hunger,...}` (raiz do cenário,
junto de `Needs`) varia só o nível de partida das necessidades de sempre. `seekBelow` (acima de `urgentBelow`): quem ninguém conduz e está à toa já procura um uso abaixo desse nível, escolhendo entre as duas necessidades mais baixas e os usos
mais fortes pelo sorteio semeado; procurando (sem urgência) nunca escolhe uso que gasta da despensa. O rótulo de minutos da oferta é `ObjectUsage.PlannedMinutes` (o que o uso leva agora com `untilFull`).
## #269: o ritmo do dia (AD-238)
O ritmo das necessidades é dado do cenário, não do código: `decayPerHour` da fome e do sono e `mealDeficit` (na raiz, `MealTimeDeficit`: o déficit de fome em que se vai comer; 0 = o padrão 65 do motor) no período, e `decayPerHour` de bexiga e higiene em `home-life.json`.
No sandbox: fome pede comida a cada ~5 h, o sono vira urgente depois de ~17 h acordado, a bexiga enche pela água do corpo (#301, AD-261: `Needs[].water {from, dryShare, sleepFactor}`, a taxa segue a hidratação de `from` e cai a `sleepFactor` dormindo, `HomeLife.Kidney`; beber apressa na hora) e leva ao vaso 4 a 7 vezes por dia. `NeedCritical` cobre todas (sono 12, higiene 14). O turno do trabalho devolve necessidades pelos `awayEffects` do cargo (almoço, pausa do banheiro).
Quem ninguém conduz nunca herda `ControlledAction` (só o corpo do jogador): o parceiro dorme na cama à noite, come e volta ao trabalho sozinho. `ContinuityBonus` 25 mantém quem dorme dormindo.
## #270: autonomia no ritmo certo e sono gradual (AD-240)
`NeedCritical` (dado, `home-life.json`) ganha `queueMax` (necessidades críticas atendidas em fila num só despertar, o sono por último), `bedtime {fromHour,toHour,sleepBelow}` (o corpo livre e sem ordem vai à cama pela hora da noite, sem esperar o crítico; `NextCheckMs` acorda na hora de deitar) e
`quietWithFreeWill` (com o livre-arbítrio ligado `career.stopKinds` sai sem `need-critical`: o tempo não cai a 1×; desligado, o aviso continua parando). O parceiro já dormia pela rotina (AD-239). `SleepRecoverPerHour` (período, `NeedsRules`; 0 = antigo): enquanto a ação é Sleep a taxa do sono do `LazyNeed`
fica **negativa** (sobe aos poucos, `Npc.SwitchSleepRate` guarda a de queda e a restaura ao acordar) e o fim da ação só limita ao teto do lugar (sem salto). A ficha e `needRates` já leem a taxa: a barra sobe no cliente sem inventar nada.

## Playtest 7: a noite inteira e o corpo livre que procura antes (AD-241)
`SleepRecoverPerHour` do sandbox caiu de 35 para **9** (queda 4/h acordado: ~16 h de dia = 64 pontos; 64 / 9 ≈ 7 h de sono): a cama boa não encurta mais a noite (`ObjectUse.DurationHours/Ms` de Sleep ignoram o bônus quando o sono recupera dormindo) e a ação termina **descansada**
(`ObjectUse.Rested`: o sono chegou ao teto do lugar de descanso, só para quem se deitou cansado) ou na hora que a rotina manda; `Sleep` em `MaxDurationHours` é 10 h. A rotina não recomeça o sono de quem já descansou, a ceia e o apagar das luzes não levantam quem já dorme. `NeedCritical.seek` (dado, `home-life.json`):
os níveis em que o corpo livre procura atender fome (45), sede (88: um copo na pia ao longo do dia, #300; nenhuma refeição é escolhida por sede), bexiga (40) e higiene (50) **antes** do crítico, como o parceiro faz por `SeekBelow`; `NextCheckMs` acorda no cruzamento (dormindo, só a linha crítica acorda, #301). Na hora de deitar, `bedtime.before` (bexiga 65) vale também para quem andou pela rua (em casa = dentro do prédio) e, com o vaso ocupado pelo cônjuge, a pessoa espera a vez em vez de deitar com a bexiga baixa (#301).

## Rodada 8: a noite e a casa (AD-242, #271)
`NeedCritical.bedtime.before` (dado, `{necessidade: nível}`, `home-life.json`: bexiga 65, higiene 60): antes de deitar, quem está abaixo do nível passa por ela primeiro (o vaso, o banho), na fila e com o sono por último: o corpo livre (`CriticalNeeds.OnWake`) e o parceiro (`ObjectUsage.TryCare`, que trocou a margem fixa de 25 pelo dado).
Ninguém acorda de madrugada com a bexiga em 9. Uso com `practice [{skill, perHour}]` (`UsePractice`): o uso exercita a habilidade do cenário enquanto dura (estante: Didática; computador, `study`: Administração, que pesa no desempenho do escritório). `PlannedMinutes` do sono é o que falta para descansar, não os 480 do catálogo.
#272 (8º teste ao vivo): a roda de objetos (`ObjectOffers`) percorre a planta inteira, não só a mobília de fábrica do tipo de prédio: a peça comprada e posta (computador, estante, banheira) é oferecida e usada como as outras (peça vendida ou sem lugar, não). O corpo livre fora de casa com necessidade crítica ou abaixo de `seek` volta para casa pelo "ir até" (`CriticalNeeds.GoHome`, aviso `need-auto` "voltou para casa"). O alvo de uma interação social tem prazo próprio (`until + 1 ms`): se quem começou largou a tarefa sem soltá-lo, ele é solto e acorda (antes ficava preso, parado em "Comendo", sem cuidar da bexiga).

## Rodada 9: a crítica interrompe a ação longa (AD-244, #273)
`NeedCritical.interrupt` (dado, `home-life.json`): `below` (nível por necessidade: bexiga 25, a vontade que aperta (#368); higiene 8, fome 10...), `actions` (ações do motor que cedem: Eat, Travel, Socialize), `tasks` (`use`, `social`, `go`), `serves` (o que a ação já atende: `Eat` atende fome e sede; `use:cook` também), `resume`, `backToSleep`, `labels`. Tenta cada necessidade que cruzou a linha, a de maior folga primeiro (a que nada atende não prende as outras). `away` (#368, `{"bladder": "toilet"}`): fora de casa, o uso do lugar onde a pessoa está: a visita lá dentro larga a conversa e usa a peça da casa visitada; fora do mapa (turno, loja, médico) e no posto do turno comum, o efeito do mesmo uso. A saída para o turno espera o uso começado abaixo da linha (o vaso); a ação do motor do parceiro não cede para a cama, que o uso só delega à decisão.
`CriticalNeeds.InterruptLong` roda no despertar (`NextWakeMs` acorda no cruzamento do nível): para o parceiro do motor e para o corpo livre sem ordem do jogador (livre-arbítrio ligado), só em casa; para, cuida (`TryCritical`), repõe o uso interrompido na fila (`resume`) e de madrugada enfileira o sono. Corpo livre na rua é levado para casa. `PlayerCommands.ReleaseBody`: soltar quem dorme não o acorda.
Cama e fogão melhores: ver [buy-and-build](buy-and-build.md).

## Rodada 11: luz automática, passo acelerado, causa do humor (AD-246, #274)
`AutoLight` (dado, `home-life.json`: `darkMarginMin` 30, `checkEveryMin` 5, `holdMin` 120): `RoomLighting` roda no `WorldClock` a cada tick e olha ao cruzar um múltiplo de `checkEveryMin`. Cômodo escuro (a luz do dia do motor, com a folga) e alguém acordado nele (NPC, visitante ou o corpo do jogador): acende a luz do cômodo se a conta de luz da casa não está cortada (`CareerWork.BlockedUse` por casa); apaga ao esvaziar, ao dormirem todos ou de dia. O interruptor do jogador grava `LightLedger.Held` e o motor não o desfaz por `holdMin`. `goOnAfterSwitch` (true, AD-322): quem o motor decide e acende a luz ao escurecer (`HomeTending`, gesto instantâneo) segue no mesmo despertar, em vez de ficar de pé até o próximo `checkMin` do passatempo.
Com corpo conduzido o passo acelerado (pulo, admin `step`/`advance`, "parado") não passa de `Players.Time.AcceleratedStepMs` (300000): a hora de 1 h ocupava cada cuidado a hora inteira e o corpo livre e o parceiro morriam de descuido em dias. `UseQueue` que sobra sem nada em curso é drenada pelo `OnWake` (`ObjectUsage.DrainQueue`); `NeedCritical.payBills` faz o corpo livre pagar a conta vencida (água e luz cortadas fechavam vaso e banho).
`NeedCritical.goalTexts` `{necessidade: {mild, critical}}`: a meta diz "cansado" até o limiar crítico do mesmo bloco e "exausto" só abaixo dele. `Moods.needReasonLowest`/`needNames`: o humor sempre traz a causa (a necessidade mais baixa, se nada mais explica). Dinheiro inicial: `InitialWalletPerNpc` (padrão 50; o casal, 120).

## Rodada 12: o casal vive sozinho (AD-247, #275)
Mesmo caminho para o parceiro e o corpo livre: `CriticalNeeds.FreeWill` vale sempre para quem ninguém conduz e `OnWake` (crítico, o que procura abaixo de `seek`, a conta, a fila) roda para ele em casa quando a decisão é à toa, comer ou dormir; só o livro de avisos (que vem das carreiras: sem `Careers` no catálogo o cuidado é o mesmo, sem aviso, #372) e a cama por uso ficam com o corpo do jogador (o parceiro deita pela rotina). `HomeLife.NextWakeMs` acorda os dois no cruzamento. Dormindo, só acorda pelo que o dado de `seek` lista (bexiga, fome, sede, higiene); diversão e companhia esperam. Na hora de deitar (`bedtime`) quem está cansado não puxa conversa (`ShouldBeInBed`) nem serve diversão antes da cama.
Passo do admin sem jogador: `SimulationHost.Plan` subdivide a hora (`Players.Time.AcceleratedStepMs`) também em mundo com `HomeLife.Catalog` (casa com vida), sem corpo; o mundo sem casa com vida segue de 1 h (custo por NPC-tick igual).
Cama premium: `ObjectUse.NightFloorMs` fixa a noite na taxa-base (7,2 h); o extra da cama paga o momento `good-bed` (`MomentTrigger.MinBed`). **Curva da noite** (#288, AD-262): `SleepNightHours` (período, pares `[pontos que faltam, horas]`, crescentes, de `[0,0]`) dá as horas da noite; a taxa ao deitar é o que falta ÷ essas horas (sandbox: 50 pontos = 7,5 h, 100 = 9,5 h; a taxa linear dava 5,6 h e 11 h). `NightFloorMs`, `BedLine`, `NextBedCheckMs` e `PlannedMinutes` leem a mesma curva; sem ela, `SleepRecoverPerHour` linear.

Playtest 11 (#275): `NeedCritical.leisure` (dado: `fun` e `social` a 30): o corpo conduzido com livre-arbítrio, à toa e fora da hora de deitar, procura diversão e companhia antes do fundo do poço (no salto de admin o conduzido ficava a 2% de companhia); não acorda a noite (fora de `seek`); quem já dorme também não troca a cama pela companhia antes de descansar (`RestedWake.ReBedLevel`; #336: quem mora só saía da cama de 10 em 10 min). O uso que o corpo está fazendo numa peça não volta como oferta (a "Fila" repetia o banho em curso).

## Rodada 13 (AD-249, #277)
O plano do dia (hábitos de refeição por pessoa, antecipação do turno, compra com motivo): [day-plan.md](day-plan.md). Bloco `DayPlan` (fora de `NeedCritical`); a ceia é `bedtime.before.hunger`.
