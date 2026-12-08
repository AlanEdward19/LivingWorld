# ADR-0065: Ritmo pessoal no mundo grande, sem tabela global de horas

- **Status**: proposto
- **Data**: 2026-12-08
- **Decisores**: dono do projeto (aprova no PR); proposta do agente nas issues #282 e #253

## Contexto
O mundo grande decidia o dia de todos por uma tabela global (`RoutineSlots`: lavrador 6–14 h, forja 7–15 h, adulto dorme 22–5 h
e conversa 18–20 h) e a saída de casa tinha janela de relógio (`StreetRules.OutingFromHour`/`UntilHour`). Pela regra do dono
("uma pessoa realista tomaria essa decisão?") isso não passa, e é a causa da #253: a turma inteira da fazenda (30+ pessoas)
começava na mesma hora (65–70% dos primeiros turnos às 6 h) e o posto mais perto da planta recebia três por célula, um bloco.
O sandbox já tira o ritmo do estado (`Rhythm.cs`, ADR-0055), mas ele depende do catálogo de necessidades da casa
(`ExtraNeeds`, `HomePlan`), que o mundo grande não tem, e anda no passo fino; o mundo grande anda de hora em hora.

## Decisão
1. O cenário passa a ter o bloco `Rhythm` (`LivingRhythmRules`, em `ActionCatalog.Rhythm`) no lugar de `RoutineSlots`. Com ele, a
   rotina de cada pessoa sai do estado dela por `PersonalRhythm` (atrás de `CareerRoutine.At`/`HoursUntilChange`, o ponto único
   que decisão, despertar, obra e testemunha da posse já usam): cronotipo (traços, sorteio fixo, fase da vida, cônjuge da casa),
   turno **do lugar** (`Shifts` pelo tipo de local do empregador, com folga e dias de descanso), nascer e pôr do sol do motor,
   horas de sono, cansaço e folga. Os conceitos e pesos são os do ADR-0055, refeitos na hora cheia.
2. A janela de saída vira clima: com `Rhythm`, o fim do dia é perto da cama da pessoa e o escuro do motor multiplica o peso de
   sair por `DarkOutingFactor` (mole, nunca portão).
3. O carregador recusa `RoutineSlots` junto com `Rhythm` e qualquer campo de janela de relógio dentro do bloco, nomeando o campo.
4. Viram `Rhythm`: `ScenarioRunner` (cenário de código), `scenarios/default.json`, os presets do menu (o seeder grava versão nova
   do preset antigo) e os períodos de mundo autorados (`medieval`, `modern`, `futuristic`, `prehistoric`, `creatures`). Seguem na
   tabela, de propósito: `sandbox-casal` (ritmo do `DayPlan`, ADR-0055) e as fixtures `test-*`, que cobrem esse caminho.
5. #253 no espaço: na lavoura cada lavrador tem um canteiro (`PlayerRules.FieldPlotCells`, 3 células = 4,5 m de lado, um por
   canteiro), num reticulado alinhado à planta.
6. A companhia da noite vai até deitar (`SocialBeforeBedHours` 0, `SocialHours` 4): com 2,5 h acabando 1 h antes da cama, o turno
   mais tarde e a volta para casa comiam a janela (adultos com social 0: 6,7% → 20%; com o dado novo, 3,7%). E Comprar com a
   despensa na meta vale abaixo do à toa: o empate no piso prendia na banca, por dias, quem estava na solidão recolhida.

## Alternativas consideradas
- Ligar o `Rhythm` do sandbox no mundo grande (plano original da #282) — exige `ExtraNeeds` e `HomePlan` por pessoa e o passo fino:
  custo por NPC-tick muito acima do teto e um segundo sistema de decisão. Reusamos os conceitos, não o código.
- Só sortear um deslocamento por pessoa na tabela global — segue sendo relógio de todos, sem folga, luz, cônjuge nem cansaço.
- Espalhar só os postos (sem mexer no horário) — a turma ainda chega junta e vive o mesmo dia; não resolve o "morto" da #253.

## Consequências
- **Positivas** (cidade-media e grande-metropole, sementes 2 e 7, 14 dias): hora de entrada espalhada (entropia 1,9 → 2,7 bits;
  hora mais comum 70% → 26% dos turnos); acordados por bloco 3×3 nas horas de trabalho 14–18 → 5–10; parados 24 h no mesmo
  lugar 0,2–1,7% → 0–1,0%; ninguém dorme por tabela, noite longa no inverno, folga do lugar, o escuro esvazia a rua sem portão.
- **Negativas / trade-offs**: goldens e hashes do cenário padrão regravados (uma vez); a tabela segue no código para o sandbox
  e fixtures (dois caminhos atrás do mesmo ponto `CareerRoutine`). A fazenda (terra comum) segue com 30–38 lavradores ao mesmo
  tempo, mas em campos de uma turma (AD-291: até 8 por campo, campos separados por uma faixa da largura deles).
- **Follow-ups**: o dia da semana virou regra do calendário (AD-293: um quarto do mês, que sai do planeta). Aberto: o passo de
  hora cheia conta 1–2 h de viagem para idas de segundos (#353, pré-existente). Fechados: o grupo do fim da tarde numa célula do lugar
  de trabalho (#354) e os cinco testes de cenário e longrunning (#356), ambos na AD-294.
