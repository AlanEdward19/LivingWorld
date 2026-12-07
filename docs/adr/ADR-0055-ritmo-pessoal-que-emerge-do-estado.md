# ADR-0055: ritmo pessoal que emerge do estado da pessoa (emenda ao ADR-0054)

- **Status**: Proposto (2026-12-06, rodada 17 da #246, issue #281; emenda ao ADR-0054)
- **Data**: 2026-12-06
- **Decisores**: dono do projeto (regra de 2026-12-06: "uma pessoa real tomaria esta decisão?"; hora fixa de relógio vira comportamento de roteiro); implementação por agente

## Contexto
O ADR-0054 pôs o plano do dia em dado, mas a hora de cada hábito ainda era uma janela do relógio (`habits[].from/to`), e a cama, o ócio e a visita seguiam outras janelas globais
(`bedtime.fromHour/toHour`, `pastimes.from/to`, `visits.fromHour/toHour/untilHour`, `goals.checkHour`) mais as faixas de sono e convívio da rotina (`RoutineSlots`). Todo mundo
dormia, comia e visitava nas mesmas horas; o vizinho de plantão noturno não existia. Ao mesmo tempo o horário do MUNDO (loja, empregador, turno) vinha de dois relógios globais
(`applyOpenHour`/`applyCloseHour`, `delivery.openHour/closeHour`).

## Decisão
1. **Horário do mundo é do LUGAR** (dado, `Careers.places` por tipo de local, mais o turno e os dias de cada cargo). Candidatar-se, comprar e entregar respeitam o horário DAQUELE lugar
   (`CareerWork.PlaceIsOpen/NextOpenMs`: vira a meia-noite, lista de dias; a madrugada pertence ao dia em que abriu). Os dois relógios globais saem.
2. **O ritmo pessoal emerge do estado**, só com o bloco `DayPlan.rhythm` (sem ele, o mundo grande segue como antes). Entram: necessidades (sono, fome), **cronotipo** (traços da
   personalidade mais um sorteio semeado, em minutos), **hábito aprendido** da própria história da pessoa (média móvel do acordar, da hora de deitar e de cada refeição), o **próximo
   compromisso** (saída do turno), o que o **cônjuge** faz (deitar e acordar juntos, comer junto) e a **luz do motor** (nascer do sol, escuro).
   - Acordar esperado = nascer do sol + `afterSunriseMin` + cronotipo + aprendido. Cada **janela de hábito** abre `afterWakeMin` depois do acordar REAL (`Rhythm.AnchorMs`).
   - **Vai à cama** quando o sono cai abaixo da linha de agora (`Rhythm.BedLine`: base, escuro, cronotipo, cônjuge dormindo, hábito, costume, **tempo de pé** (`awakePts`: quem está acordado há mais de `awakeFromMin` tem mais sono), e 100 se o compromisso não deixa
     tempo de descansar). **Levanta** pelo compromisso ou pelo acordar esperado (`Rhythm.WakeTargetMs`), quem trabalha à noite dorme de dia.
   - O barulho acorda (17c, item 6i): cada uso declara um volume em dado e o que chega ao dorminhoco é o volume menos distância e paredes; ninguém é acordado por "ser o cônjuge".
2b. O passatempo e a visita pesam por estado, não por janela: o jornal de vagas não tem mais janela nem cláusula de luz (o horário do empregador já vale na entrevista, `NextOpenMs`); a revisão das metas vem de `reviewAfterAwakeMin` acordada, sem sono pedindo cama. Para a revisão ser barata durante horas, a busca de lugar de móvel vale por casa e peça até a casa mudar (`HasRoom`, conta pura, fora do hash).
3. **Costume social é pressão SUAVE, nunca portão**: "janta-se à noite" (`habit.custom`, `bed.custom`) puxa a janela e a linha da cama; "não se visita à noite" é `visits.custom.darkFactor`
   (a chance cai no escuro, não zera). Nenhuma hora proíbe.
4. **Estado canônico novo**: `Careers.Rhythms` (por pessoa: dormindo, último acordar e deitar, desvios aprendidos, deslocamento por refeição, pendente). Lista ordenada, salva e
   carregada com o livro, no hash só quando preenchida (o mundo grande e os saves antigos não mudam). O aprendido só vale a partir do próximo acordar (`Pending` vira `Min` ao
   acordar), então as janelas de um ciclo são constantes e refeitas depois de salvar e carregar dão o mesmo.
5. **Sem retrocompatibilidade**: `bedtime.fromHour/toHour/sleepBelow`, `pastimes.from/to`, `visits.fromHour/toHour`, `retry.untilHour`, `goals.checkHour/windowHours`, `habits.from/to`,
   `applyOpenHour/applyCloseHour` e `delivery.openHour/closeHour` são recusados pelo carregador com o caminho do campo (mundos antigos são descartáveis).
6. **Emenda da revisão (17b)**: (a) só um sono LONGO (`minSleepHours`) que a pessoa mantém de pé por `tripReturnMin` é o acordar do dia; a ida ao banheiro de madrugada não move acordar, âncora nem hora de deitar, e voltar à cama na mesma noite é o mesmo sono;
   (b) o cônjuge que levanta não acorda mais o outro por regra própria: o que acorda é o barulho (6i); o acordar do dia de um sono longo é lançado (`CommitWake`) também quando o corpo deita de novo depois de `tripReturnMin` sem uma olhada entre os dois, e a hora de deitar aprendida vem desse lançamento;
   (c) a cláusula `dark` do jornal de vagas era portão 0/1 e saiu; a visita no escuro é taxa (`darkFactor` 0,05) e a corrida do horário é do lugar; (d) o acordar aprendido usa o caminho curto de 12 h e ignora desvios acima de `maxLearnMin` (turno, susto);
   (e) a curva de partida das necessidades é lida pelo acordar esperado de cada um (`rhythm.startWakeHour`, o acordar para o qual a curva foi desenhada), não pelo relógio; (f) o livro de ritmo de quem morreu é podado à meia-noite;
   (g) o pedido da compra não espera a loja abrir; o que espera é o despacho dele (`HomeFreight.NextDeparture`); a olhada dos desejos só se repete se o dinheiro ou a casa mudou.

6i. **Emenda 17c: o barulho acorda, mesma regra para todos** (`Noise.Emit`, `DayPlan.rhythm.noise`). Ao COMEÇAR um uso de objeto o motor calcula, só para os dorminhocos da mesma casa, `recebido = volume(uso) − perMeterDb·distância − wallDb (cômodo diferente)`.
   O limiar vem do estado: `thresholdDb` + `deepDb` (sono fundo, cai até `deepHours` de sono) + `tiredDb` (quanto mais cansado, mais fundo) + sensibilidade da pessoa (sorteio semeado, `sensitivityDb`). A chance é `(recebido − limiar)/rangeDb` e UM sorteio semeado por
   evento decide; quem acorda volta à cama pela linha de sempre se está cansado, ou levanta se descansou. Vale para o cônjuge, o jogador e o corpo conduzido (o corpo acorda e o jogador segue no comando; possessão de admin não é exceção). `WakeMate` e `rhythm.spouse` saíram (recusados pelo nome).
   O cochilo (sono curto depois de pouco tempo de pé) não é "dormindo" no livro; o cônjuge só conta como "já levantou" para a soneca do outro por `wake.mateUpWithinMin`.

6j. **Emenda 17d**: nada de memória que dependa de mais que o estado canônico (a das metas saiu; a das janelas tem chave com âncora estável e turnos/refeições): carregar o mundo dá o mesmo mundo. O ruído lê quem está dentro do prédio (`AliveNpcIndex.InsideOf`, derivado, observador de `Interior`), a cama onde o corpo está e o início do sono em `ActionStartedAtMs`;
   parede é mudança de cômodo na linha entre as células. `wake.backToBedMin`: quem foi acordado e segue cansado volta à cama (dia ou noite), sem passatempo no meio.

6k. **Emenda #283**: o barulho tem fontes de evento (`noise.events`: campainha, despertador, porta, carro; `noise.social`: a conversa) e contínuas (`noise.continuous`), que sorteiam de novo na troca de faixa do sono de quem dorme (`noise.bands`), por evento agendado
   (`BodyTaskSystem`, carga `fonte|início|n|último|chave`), nunca por tick. O sorteio segue um por (instante, fonte, dorminhoco), semeado; a mesma regra para jogador e NPC. Geometria de portas abertas/fechadas fica para quando o mundo tiver estado de porta.

- Dois vizinhos de cronotipo e emprego diferentes têm dias visivelmente diferentes; o plantão noturno dorme de dia e come no ritmo dele; o casal ainda deita, acorda e come junto quando cabe.
- Custo: o ruído é conta só na emissão (0,01 KB por NPC-ciclo); o resto é o que a rodada faz as pessoas fazerem (mais idas e vindas), e o `PlayerGround.At` deixou de gerar a pegada do prédio a cada célula (AD-255). `NextBedCheckMs` troca o despertar horário da cama por um cálculo fechado; a tarde livre passa a olhar a cada `checkMin` durante toda a vigília (medido no relatório da rodada).
- **Mundo grande (C)**: o `BehaviorDecisionSystem` só troca a rotina de sono/convívio quando `Rhythm.Applies` (precisa do catálogo de necessidades e do bloco `rhythm`); os `RoutineSlots`
  do mundo grande ficam como estão (sem mudar goldens). Levar o ritmo à vila grande é a etapa seguinte (plano em `.specs/features/fatia-jogavel/round-17.md`).
- Horas que restam em código/dado e por quê (limites externos): ver `docs/domain/day-plan.md` (seção "O que ainda tem hora").

## Alternativas descartadas
- Manter as janelas e só "embaralhar" por pessoa: continua um relógio, só que mais espalhado.
- Guardar a hora de cada refeição por dia no livro: crescimento sem teto; a média móvel por hábito basta.
