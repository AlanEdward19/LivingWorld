# O calendário social, o turno que segue a luz e os costumes (#149)

O ritmo de cada pessoa ([large-world-rhythm.md](large-world-rhythm.md)) já dava cronotipo, turno, folga do lugar e cama. Faltava o que é **de todos ao mesmo
tempo**: o dia de descanso, a feira, a festa, e o casamento ou a morte que junta gente. E a jornada da roça era de 8 h o ano inteiro: no inverno trabalhava-se
no escuro, no verão parava-se às 14 h. O Estatuto dos Artífices de 1563 manda trabalhar do amanhecer à noite no inverno e das 5 h às 19 h no verão.

## O dado (`Rhythm.Calendar`, `Rhythm.Shifts[].Season`)
Tudo opcional: sem os blocos (ou com o calendário vazio) o mundo é byte a byte o de antes. O carregador recusa o que não vale, nomeando o campo.
- **`Season`** `{DaylightShare, MinHours, MaxHours}`: a jornada do turno é essa parte do dia claro, entre os limites. Nos mundos do menu a roça usa 0,66, de 6 a
  11 h; a ferraria trabalha à luz do fogo e fica nas 8 h.
- **`IdleJoinHours`** (0 a 6; o menu usa 2): quem está à toa e em até essas horas entra no turno, na conversa ou na cama segue à toa até lá, sem decidir
  outra coisa no meio.
- **`Calendar.Days[]`** `{Id, Name, Weekdays | DaysOfMonth + Month?, CultureIds?, Works, FromHour, ToHour, Square, Market, Friend, Home, Builders}`: em que dias cai, para que
  culturas (ausente: todas), se há turno, e quanto soma a cada destino do tempo livre entre `FromHour` e `ToHour`. A semana e o mês são os do `WorldCalendar`.
- **`Calendar.Customs[]`** `{Kind, AfterDays, FromHour, Hours, Place, MinAffection, NeighborCells, MaxGuests}`: `Wedding`, `Funeral` ou `Christening`.
- O menu tem o sétimo dia de descanso, a feira do dia 15, quatro festas no ano e os três costumes (`ScenarioRunner.DefaultSocialCalendar`). O preset já gravado
  ganha o calendário numa versão nova; o turno só muda se ainda for o do código.

## A conta
- **O trabalho dura o turno**: com `Season`, a ação de trabalhar vai até o fim do turno do dia (5 a 11 h), não as 8 h do catálogo.
  Ele acaba no posto, sem o passo da lida: quem escolhe ficar mais fica de fato, e quem sai usa o caminho que já é conhecido.
- **Sem turno** (`Works: false`): o dia é de folga para todo ofício (`PersonalRhythm.Fill`), com o acordar mais tarde da folga.
- **A ceifa não espera a folga**: com a roça dela madura, quem lavra trabalha no dia de descanso da semana (a festa do ano fica). Num verão de chuva são poucos os
  dias em que se ceifa; sem isto o grão caía no campo e uma vila acabou de fome (semente 437). A Igreja medieval já dispensava o domingo na colheita.
- **A folga é o dia da casa** (#1338): quem trabalha a semana toda cata a lenha ou caça na folga, sem esperar a despensa acabar (a lei inglesa de 1390 queixa-se dos
  lavradores que caçam nos dias santos). Até anoitecer a festa não o chama; o casamento e o velório, sim, e quem tem um deles hoje só vai à mata se não há mais ninguém.
- **A casa em chamas chama a família da festa**, no tempo de alguém correr até lá; a festa marcada numa casa que queimou cai, e o velório vai para o largo ([fire.md](fire.md)).
- **A rua chama**: num dia que soma peso a largo, feira ou conhecido, a janela de companhia abre perto de `FromHour`, cada um na hora do seu cronotipo, também para o idoso; o largo entra na escolha até
  três vezes mais longe que de costume; quem está em casa não fica só porque já está lá, nem porque a família está na sala.
- **Costume** (`Customs.Call`): o casamento, a morte e o nascimento chamam os da casa e os parentes de primeiro grau, depois quem gosta deles
  (`MinAffection`), depois os vizinhos (`NeighborCells`), até `MaxGuests`. Criança não é chamada (vai quem a leva). Cada um guarda `Npc.Invitation`; na hora
  marcada a rotina é estar lá e conversar: o turno em curso acaba na hora do costume, e a obra, o gosto de ficar no posto e o que falta por dentro esperam.
  O velório do menu é às 14 h: quem vai perde o fim da jornada, não o dia. Cada um vai a um costume por dia e guarda os
  dos dias seguintes (`Invitation.Next`); o velório de um dos seus toma o lugar da festa de outro no mesmo dia.
- **Sem motivo não há festa** (`Customs.CallOff`): o convite guarda quem é celebrado (`Of`, `With`). Se o noivo ou a criança morre, parte ou é banido, a festa cai para
  todos, e também a proposta que alguém conduzido ainda não respondeu; o velório fica. No dia seguinte ao costume o convite sai do arquivo salvo.
- **Quem não pode ir**: o preso, o cativo, quem está fora do mundo, de cama, de resguardo ou depende de cuidado não é chamado a outra casa, e o convite de quem
  ficou assim depois não o move. O que é na casa dele não pede sair dela.
- **Quem um jogador conduz** recebe o convite como proposta ([player-choices.md](player-choices.md)): sem o sim não há convite, e com ele quem anda é o jogador.
- **Encontros**: ninguém vai à festa deixando só a criança pequena ([small-children.md](small-children.md)); o ritual em curso não é largado pelo convite; a roda
  de oração e a folga dividem o domingo; o corpo no chão é buscado antes do velório; salário, aluguel e parcela são do mês, e a folga não os muda.
- **O corpo vem antes**: a rotina é só o termo de hábito da decisão; fome, sede, sono e doença passam na frente, na festa como no turno.
- **Mutirão** ([build-works.md](build-works.md)): com folga semanal no calendário, a casa se levanta nela, todos juntos, com até `Builders` (12 no menu)
  parentes e vizinhos além dos de sempre; a família da casa guarda também o dia de semana que já tirava para a obra (quem lavra dá mais um dia por semana na
  entressafra, como antes). Sem calendário, o dia de cada um sai do id. Ninguém larga um dia de turno por ele na semeadura nem na ceifa.
- **A folga fecha o posto, não a cura nem a guarda**: a guarda ([crime-and-justice.md](crime-and-justice.md)) é o número de guardas vivos e não tem expediente; o parto
  e a ferida não esperam um posto aberto; o acamado tem alguém em casa em 60% das horas do dia na folga e em 61% no dia comum (`RestDayCareTests`).
- **A colheita segue a luz** (AD-180): o rendimento por hora já era escalado pela luz do dia, então a jornada nova não muda a conta da terra.

## Histórico
`CustomCalled` (`npcId|costume|chamados|tick|x|y`), com causa no casamento, na morte ou no nascimento. Significância baixa: o fato que fica é o que convocou.

## Custo
Nenhum despertar novo: os limites do dia entram nas bordas do plano que a pessoa já faz. O pico de despertares num tick cai de 0,85 para 0,83 por
pessoa contra a vila sem calendário, e é um terço menor do que com todos no mesmo relógio (`RoutineYearTests`). A lista dos dias de hoje é calculada uma vez por dia; a busca de
convidados corre só no fato que convoca: 100 mortes num dia, em 1.000 pessoas, somam 1,5 ms. Perguntar se a roça está madura custa 15 ns.

## De quem é o calendário
Decidido pela orquestração, por delegação do dono, reversível: o calendário é do período, e a cultura pode ter dias próprios (`CultureIds`); o povo que se separa
leva o dele. A religião entra aqui só como data e costume. A jornada de verão vai até 11 h.

## Testes
`SocialCalendar149Tests` (desligado = igual, cada parte muda o hash, folga, cultura, datas, recusas, velório, gravação, mutirão) e `RoutineYearTests` (um ano, 20
seeds: pico de partida, conscienciosos mais cedo, festa, verão e inverno, comida do ano em `tests/baselines/routine-year.json`, convidados que vão). Os
encontros com família, noivado, corpo conduzido, fé, economia e quem não pode sair: `MindEncountersTests`.
