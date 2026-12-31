# Carreiras e contas da casa como dado (#263, épico #246)

Emprego, turno, desempenho, promoção, salário e as contas da casa: **nada disto está no código**. O motor só conhece o mecanismo; cargo, nível, horário, salário,
o que pesa no desempenho e o valor de cada conta são o catálogo `scenarios/catalog/careers.json` (embutido; o período o estende com
`CatalogExtends: ["careers"]`) e o período `sandbox-casal.json`. Decisão: AD-229. Sandbox: [sandbox.md](sandbox.md).

## Catálogo (`Careers`)
- `rules`: `weekDays`, `dayNames` (só rótulo), `noticeLeadHours` (aviso antes de sair), `graceHours` (tolerância depois do começo), `absencesToFire`, `billHour`,
  `searchValidHours` (validade da busca), `idleSearchPerDay` (chance de quem ninguém conduz procurar vaga), `noticeKeep`.
- `careers[]`: `employerType` (o `LocationType` do empregador), `commuteMin` (ida e volta, fora do mapa), `skillId` (habilidade que pesa e cresce com o trabalho),
  `performance {needs:{id:peso}, skill, practice}`, `search {baseChance, perSkill}` e `levels[]` com cargo (`like: "<id>"` copia de outro cargo da mesma carreira, ou de `plainShift`, o que faltar), `wagePerHour`, `startHour`, `hours`, `days`, `minSkill`,
  `promoteAt`/`promoteAfter`, `demoteBelow`/`demoteAfter` e `awayEffects` (o que o turno dá ao corpo por hora: refeição, café, cansaço).
- `bills[]`: `fixed`, `everyDays`, `dueDays`, uso medido (`meterUses`: ids de uso ou toggle do catálogo de objetos, `perHour`), `lateFeeRate`, `cutAfterDays` e `blocks`
  (os usos que o corte desliga). A luz mede as lâmpadas ligadas (`light:on`, amostra horária); a água, as horas de chuveiro, pia e vaso.
- Objeto `newspaper` (jornal de vagas) com o uso `search-job` (`toggle: "job:search"`): ao terminar, lista as vagas reais. O período o põe na mobília.

## O mundo (`world.Careers`, `CareerLedger`)
Livro esparso (nulo sem carreira: fora do snapshot e do hash; mundos sem o catálogo não mudam). `Jobs` (carreira, nível, empregador = um `Workplace` com caixa, sequência
boa e má, faltas, turno em curso), `Bills` (por casa e conta: uso medido, valor aberto, multa, vencimento, corte), `Notices` (avisos numerados para a tela) e `Searches`.
`CareerStart` no período põe quem já começa empregado (`{Member, Career, Level, Employer}`; `Employer` é o índice em `Workplaces[]`).

## O turno (`CareerSystem`, de hora em hora, + evento agendado da volta)
1. **Aviso**: `noticeLeadHours` antes de sair, quem o jogador conduz recebe "Hora do trabalho em 1 h" (verbo `go`).
2. **Saída**: NPC sai sozinho na hora (`start − ceil(commute)`); o jogador escolhe "Ir ao trabalho" (oferta `job`/`go`, na janela do turno). O corpo para o que fazia,
   sai da casa e **some do mapa** (`IsAway`: fora do interior, da projeção da cidade, das ofertas e da rotina); o motor simula o turno. Chegar depois do começo é atraso (desconta horas e desempenho).
3. **Volta** (evento no instante exato): o corpo reaparece na soleira, o turno dá o `awayEffects`, a habilidade pratica, o desempenho conta e o empregador paga.
4. **Falta**: sem sair até `start + graceHours`, sem pagamento, desempenho 0 (turno ruim) e `absencesToFire` seguidas demitem.
5. **Desempenho** (0–100) = média ponderada das necessidades, da habilidade e do humor (`performance.mood`, #263), medida na saída; **promoção** com `promoteAfter` turnos ≥ `promoteAt` (e `minSkill` do nível seguinte),
   **rebaixamento** com `demoteAfter` abaixo de `demoteBelow`; no primeiro nível, demissão.
6. Corpo no trabalho não responde (409 "você está no trabalho até HH:MM"); o cliente passa a conduzir a outra pessoa da casa.

## Dinheiro (moeda conservada)
Salário = `wagePerHour × horas trabalhadas`, debitado do `Treasury` do empregador, com a mesma retenção de `EconomyRules.WageTaxRate` da folha (vai ao tesouro da cidade) e o líquido
na carteira; caixa curto paga o que há, loga `WageUnpaid` e avisa; `rules.unpaidShiftsToLeave` turnos curtos seguidos e o empregador dispensa (aviso `laid-off`, #423, AD-356): a pessoa procura outra vaga. `rules.cashReserveDays` (#694; 28 nos quatro mundos de herói, 0 = desligado): só abre vaga quem guarda esses dias da folha inteira com o novato, e abaixo da metade sai o último contratado (`CareerJob.HiredMs`), um por vez, para a folha não gastar a moeda da reposição; o último assalariado sai se o caixa não paga a semana seguinte dele. O posto com encomendas de fora (`workshop.orders`) paga as próprias horas: abre com o caixa de duas semanas dele, que o estoque não gasta, e sai por último. O escritório que vende para fora e a escola pública: [service-income](service-income.md). O período muda uma regra e herda as outras com `"rules": {"fragment": true, …}`. Conta paga sai das carteiras da casa (a de quem paga primeiro) para o tesouro da cidade. Nunca nasce moeda
(`Careers263Tests`). O `WagePaymentSystem` mensal e `Npc.Employer` não são tocados: quem tem carreira no livro não entra na folha de ofício.

## Procurar emprego
Usar o jornal termina com a lista de vagas reais (empregador do tipo da carreira, vaga livre no livro, caixa para o turno, habilidade mínima). Candidatar-se (oferta `job`,
verbo `apply:<carreira>@<empregador>`) sorteia pelo RNG semeado com `baseChance + perSkill × habilidade`; contratado entra no nível 0 e abre as contas da casa. A busca vale
`searchValidHours` e é gasta ao candidatar-se. NPC desempregado de casa de carreira olha as vagas sozinho (`idleSearchPerDay`).

## Contas
À hora `billHour`: emite a do período (fixo + uso medido), avisa um dia antes, cobra multa uma vez no vencimento e **corta** o serviço depois de `cutAfterDays` (o uso
recusa: "Água cortada: conta em atraso"). Casa sem jogador paga sozinha antes do vencimento, se pode; a do jogador paga em "Contas" (E em casa), que religa o serviço.

## Contrato e cliente (só aditivo)
Ficha do NPC: `career {job, bills, notices, listings, dayNames}` (omitido sem carreira). Ofertas `job` e `bills` com `uses` (texto do dado) e verbos `go`, `apply:…`, `pay:…`.
Cliente: linha do emprego e da conta no cartão, painel **O** (`career_panel.gd`), avisos novos uma vez, passo de captura `career` e `careerpanel`.

## Custo
Sem carreira no mundo o sistema sai na primeira linha (`world.Careers` nulo) e o corte da rotina é uma checagem de nulo: medido em 400 pessoas, 20 dias, melhor de 5 rodadas, 0,81 µs/NPC-tick sem o `CareerSystem` na lista e 0,74 com ele (dentro do ruído). Com carreiras só quem está no livro paga o turno (por hora, O(empregos)).

## Fora desta fatia
Carro e carona (#296: hoje todo mundo vai a pé); a retomada da casa no despejo (sai o aviso, a casa segue com o inquilino); entrega de contas pelo correio.

## #267: turno sem armadilha
`CareerWork.NoticeOnTakeover` (ao assumir o corpo na janela do turno sem o aviso dela no livro), `Careers.rules.stopKinds` (ficha `career.stopKinds`) e `career.mates` (quem mais da casa tem emprego: `away`, `returnMs`, `returnText`).
A volta (`Return`) põe o corpo conduzido logo depois da porta (`EnterHome`). `POST /players/{id}/accelerate` com `{untilReturn:true}` salta até a volta do primeiro da casa (409 se ninguém está fora). Ver [sandbox.md](sandbox.md).

## #268: emprego guiado
Ler o jornal lista as vagas (cargo, empregador, salário) e o cliente as abre na roda com "Candidatar-se" (`career.listings`, com `commuteMin`). `CareerWork.BeginApply`: com `Careers.rules.applyAtEmployer` e o corpo longe do empregador
(`applyReachM`), o motor põe o corpo a caminho (o mesmo `PlayerGo` do "ir até", candidatura guardada em `JobSearched.PendingCareer`) e `OnArrived` a corre na chegada. Fora do horário de atendimento do lugar (#281: `places[].hours` da carreira, por lugar e dia da semana; `applyOpenHour`/`applyCloseHour` saíram) vira entrevista marcada para a próxima abertura (`later`, aviso `interview`); dentro, o sorteio decide: contratado ou recusado com a chance dita. Desfechos da interação: `done`, `refused`, `going`, `later`.
- **Entrevista que acontece (#246, AD-237)**: a candidatura fora do atendimento guarda a vaga (`JobSearched.PendingCareer/Employer`) e a hora (`InterviewAtMs`); `CareerSystem` a roda na abertura (`CareerWork.RunInterview`): com o corpo no empregador decide (contratado ou recusado com a chance), longe perde a vez e o aviso diz.
## #269: rótulos honestos (AD-238)
A ida do jornal e do turno vem da rota real da soleira de casa à do empregador, no passo do corpo (`CareerWork.CommuteMsOf`); `commuteMin` do cargo só vale sem rota. O aviso `interview` sai do livro quando a entrevista tem desfecho (`hired` ou `rejected`).
"Pagar" as contas já é verbo da roda (`pay:<conta>`, oferta `bills`). A medida de ambiente do humor (`Cômodo feio`) só existe em moradia (`RoomBeauty.Ambient`).
## #270: turno vivo e avisos (AD-240)
Os `awayEffects` do cargo correm **hora a hora** durante o turno (`CareerWork.ApplyAway`, no `CareerSystem` horário e no retorno; `CareerJob.AwayAppliedMs`), não de uma vez na volta, e o nível ganha `breaks[{name, afterHours, gains[{need, amount}]}]` (almoço, café, banheiro) que caem na hora delas:
fome, sede e bexiga de quem trabalha não afundam oito horas (antes: bexiga 13, fome 39). Faltar ao turno avisa "Faltou ao trabalho: X perdeu o turno de hoje (n de 3). Sem pagamento; …" (`absent` também em `stopKinds`). `rules.holdKinds` (`career.holdKinds`): os avisos que o cliente segura mais tempo na tela
(`hired`, `rejected`, `absent`, `fired`, `promoted`, `demoted`). Pagar a conta pela roda de casa (`interact bills pay:<conta>`) tem teste de ponta a ponta.
Playtest 7 (AD-241): `rules.freeWillGoes` (dado): o corpo conduzido com o livre-arbítrio ligado e sem ordem de andar ou usar sai sozinho para o turno na hora de sair (`CareerSystem`), como o parceiro; desligado, quem não vai perde o turno ("Faltou ao trabalho").

## #271: despertador, turno com vida inteira, conta que apaga a casa (AD-242)
`rules.alarmLeadHours` (dado, 1): `CareerWork.Alarm` acorda quem dorme e tem turno hoje essa quantidade de horas antes da hora de sair (que já conta a ida real); aviso `alarm`. Sem o dado, dorme até sair.
`awayEffects` ganham diversão e social que cobrem a queda do dia (fun +1,2/h no escritório, +1 no ensino): o corpo volta do turno com a diversão perto da de antes, não em 0. A conta cortada cuja `blocks` tem `light:on` apaga as lâmpadas ligadas da casa (`CutLights`) e o aviso diz quantas; a de água também mede e corta a banheira (`bath`).
O diário (`PlayerDiary.Grouped`) junta os fatos iguais do mesmo dia numa linha com `count` ("Recursos foram perdidos (×24)"); marcos e o que o jogador fez nunca se juntam.
#272: a saída livre para o turno vale na janela `[hora de sair, começo do turno]` (quem comia ou tomava banho na hora cheia saía na seguinte, em vez de faltar). O diário do corpo lê também o livro de carreira (`hired`, `paid`, `returned`, `absent`, `bill-*`: "Contratado", "+72 salário"), com o texto do motor.

## Rodada 12 (AD-247, #275)
Saída para o turno: com o livre-arbítrio, na última hora da janela (`hod == startHour`) quem ainda está num uso longo larga o uso (e a conversa, e o "ir até") e sai: só a ordem de andar ou agir do jogador vence; antes disso espera o fim do uso. Contas do sandbox em dado (`careers.json`): IPTU 60 e água 10 por hora de uso (eram 90 e 30: ~365 por semana contra 240 de um salário; agora ~160).

## Rodada 13 (AD-249, #277): o turno e o humor
`awayMood` (`Careers.rules` e `careers[]`, necessidade → peso): o que o turno dá por hora (`awayEffects`) vale 1 + peso × (humor − 50)/50 (0,2 a 2); a carreira vence a regra geral. A diversão do turno passa a depender do ofício
(escritório 0,9, escola 0,4; a escola ganha diversão no recreio), das pausas (`breaks`) e do humor, tudo em dado. A saída para o turno agora é antecipada: [day-plan.md](day-plan.md).

## #285: cargo no local (AD-257)
`careers[].calls` (#427): o ofício chamado em casa (exige `onSite`); no turno, o chamado vira o destino do trabalho. Ver [repair-by-person](repair-by-person.md).
`careers[].workshop` (#498: as horas no posto fazem as peças da loja e as encomendas de fora) e `careers[].outsideCalls` (#491: o chamado fora do mapa): [outside-trade](outside-trade.md).

`careers[].onSite` (dado): o empregador é um prédio do bairro e o corpo **trabalha nele**, sem sair do mapa. O horário do nível (começo, horas, dias) vira a rotina da pessoa (`CareerRoutine`: trabalho no horário, fora dele a rotina de quem não tem ofício) e `CareerSystem` conta o turno (`CareerWork.TickOnSite`): na janela de sair quem ninguém conduz vai ao posto (`LeaveForPost` → `BehaviorDecisionSystem.GoToWorkNow`; antes do começo o afazer em curso termina, depois é largado; a necessidade crítica vem antes); o turno começa quando o corpo é visto no posto no horário (atraso tira do desempenho); cada hora que começa no posto conta (`CareerJob.WorkedMs`, `OnPost`) e dá os `awayEffects` e pausas do nível; no fim do horário o posto fecha (quem ainda trabalha larga), paga as horas do caixa do empregador, treina a habilidade e avalia. Falta é não aparecer no turno; o turno de hoje segue sendo o compromisso do plano até acabar (`NextShift`).
A contratação põe na equipe do prédio (`Workplace.Hire`), a demissão tira; o posto ocupado não é vaga; quem tem cargo sai da folha do mês (`Payroll.Due`); com o catálogo de carreiras a contratação e a troca de ofício genéricas não preenchem vagas (só a carreira). Sandbox: Seu Joaquim (`comercio`, 07–15, 6/h, Atendimento 60) e Seu Tomás (`marcenaria`, 09–17, 7/h, Marcenaria 60), seg–sáb; `RoutineSlots: []`; mercado e loja com 2 vagas (caixa e vendedor seguem abertos).

## #302: a ida ao posto é a do caminho (AD-259)
A ida contava em horas inteiras (o trajeto de um minuto saía uma hora antes); desde AD-297 sai no minuto (abaixo). No passo fino quem chega ao posto antes do turno **espera lá** (`BehaviorDecisionSystem.WaitsAtPost`: no posto, a caminho ou trabalhando, e o próximo trecho da rotina é trabalho dentro das horas da ida de casa; `TickOnSite` não fecha o posto antes do turno de hoje): sem isso a rotina da hora (ócio, sono) a mandava de volta e a hora de sair a punha a caminho de novo, num vaivém de 1 a 1,4 h por dia. A caminhada da visita (`Visits.Hop`) anda o trecho que cabe no tempo desde o último passo (uma célula a cada `CellM / WalkMps`), não uma célula por passo do laço (5 min no acelerado). O passeio que um plano de comida em curso impedia de guardar o destino virava viagem parada; a causa saiu na #319 (AD-265): a refeição do catálogo da casa cumpre o plano de comer do motor (`HomePlan.NoteServed`), e o desvio do passeio saiu. Medida (14 dias, sementes 275 e 11): viagem de 1,4 h para 0,3 h por dia (Tomás), visita a pé de ~1 h para 0,1 h; teste `NeighbourWalks302Tests`.

## #263 (lacunas): humor no turno, aluguel ao locador, ida a pé no minuto (AD-297)
`careers[].performance.mood` (0,6 em todo ofício): a nota do humor (a mesma da aceitação social) entra na média do desempenho; quem sai brigado rende menos e a promoção e a demissão leem a nota. `bills[].tenantsOnly` (o `aluguel`, 280 a cada 28 dias) só cobra a casa do livro de inquilinos (`Tenancies` do cenário: Helena e Marcos no imóvel de Seu Joaquim) e paga **a carteira do locador**, não o tesouro; `evictWarnDays` (7) depois do vencimento sai o aviso `evict-warning` e a casa conta o aluguel atrasado (`Household.RentArrearsMonths`).
**Retomada** (#355): `evictAfterDays` (14, maior que o aviso) dias depois do vencimento sem pagar, o locador retoma a casa (`CareerWork.Evict`): ela sai do livro `Tenancies`, as contas do imóvel saem com ela (a dívida fica com o locador; a moeda não se cria nem some), o despejo vira `WorldEventKind.Evicted` (a psique de cada morador e o momento `evicted` do humor o vivem), avisos `evicted` (casa) e `house-retaken` (locador). A família vai para onde `evictTo` diz: `kin` = a casa de um parente vivo (cônjuge, pais, filhos, irmãos) com moradia, sem nenhum a rua; `street` = sem teto. Quem vai morar com parente não abre conta do imóvel (a luz da casa é uma só). Teste `CareerGaps263Tests` (com e sem o dado; `kin` e `street`).
`rules.commuteMarginMin` (10): quem vai a pé sai no começo menos a caminhada real menos a folga (`CareerWork.LeaveMs`; no passo fino o evento `w` de `CareerSystem`), não na hora cheia: o casal saía às 07:00 para 1 min de caminhada e sai às 07:50. No mundo de hora em hora a saída segue na hora cheia (o hash não muda). O plano do dia segue lendo a hora cheia da janela (`NextShift`: estável entre o passo fino e o acelerado da noite); a manhã ganha 50 min em casa e `pastimes.leaveSlackMin` vai de 120 a 170 (o lazer para à mesma hora de antes, ~3 h antes do turno). Quem chega ao posto do bairro antes do horário começa a ação de trabalho na hora do turno (a ação não acaba 5 min antes do fim), e quem sai para a visita se veste na porta pelo frio da rua, não pelo do cômodo. Quem volta do turno e emenda banho e TV também revê os desejos da casa nesse despertar (ver [day-plan](day-plan.md)).
