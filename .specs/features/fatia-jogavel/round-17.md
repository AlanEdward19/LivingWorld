# Rodada 17 (#281, épico #246): horário do mundo por lugar e ritmo pessoal pelo estado

Decisão: [ADR-0055](../../../docs/adr/ADR-0055-ritmo-pessoal-que-emerge-do-estado.md) (Proposto, emenda o 0054). Doc de domínio: `docs/domain/day-plan.md` (seções "O ritmo pessoal" e "O que ainda tem hora").

## O que mudou
- **A (mundo)**: o horário de abrir/fechar é de cada lugar (`careers.json`: `places[].openHour/closeHour/days`, `startHour/hours` do cargo). Saíram `applyOpenHour/applyCloseHour` e `delivery.openHour/closeHour`. Candidatura, entrevista e entrega esperam a abertura DAQUELE lugar.
  Carreiras novas (`caixa`, `vigia`, `vendas`) usam tipos de local que já existem: um local novo muda a planta da cidade e quebra os testes de geometria.
- **B (pessoa)**: hábitos (`afterWakeMin` + `spanMin` do acordar real), cama (`BedLine`), tarde livre, visita e compras leem o estado da pessoa (`Rhythm.cs`). Saíram as janelas globais de hábito, cama, passatempo, visita, compra e as faixas `Sleep`/`Socialize` da rotina do sandbox.
- **C (mundo grande)**: adiado. O modelo só liga com `DayPlan.rhythm`; as `RoutineSlots` e `StreetRules.OutingFromHour/UntilHour` do mundo grande ficam, os goldens não mudaram (nenhum AD novo).

## O dia de três pessoas (semente 277, segundo dia, sonda `Round17ProbeTests` local)
| | Antes (`ab996072`) | Depois |
|---|---|---|
| Marina (professora) | turno 07:00-14:00, cama 22:25 (sono 41) | turno 07:00-14:00, cama 22:05 (sono 50): chega à cama menos exausta |
| Helena (a de cronotipo mais tardio) | turno 07:00, cama 22:25 | turno 07:00, cama 22:40: o cronotipo empurra a cama |
| Marcos (vigia, extrovertido e impulsivo) | trabalha 08:00-17:00 como todos, cama 22:05 | dorme às 13:15, está de pé às 20:00, turno 21:00 (o teste confere que o café dele é depois do meio-dia) |
Antes os três dormiam entre 22:05 e 22:40 e comiam nas mesmas janelas; agora o vigia vive ao contrário do casal e o casal ainda come e deita junto quando o estado bate.

## Testes (cada um nomeia o controle que o faria falhar)
- `Round17RhythmTests`: cronotipo (controle `spreadMin = drawMin = 0` dá 1 só hora), vigia dorme de dia e toma o café à noite (confirmado: com a âncora e a linha de cama trocadas por relógio global o teste falha), linha da cama (`spousePts`, `awakePts` em 0), hábito aprendido (pendente até o próximo acordar, salva e carrega; `learnShare = 0`), livro determinístico e reaberto igual, carregador recusa `from`, `checkHour`.
- `DayPlanReviewTests` (revisão só depois de `reviewAfterAwakeMin`; controle 840), `Visits272Tests` (`darkFactor` mole), `Round17PlacesTests` (lugares), Playtest4/7/11/17, Round16 e JobPaper seguiram o ritmo pelo estado (rodaram sem afrouxar limite, salvo o item abaixo).

## Custo (17b: alternado base / agora / controle, 3 rodadas x 5 repetições, mesma máquina, 7 NPCs, 20 dias)
O controle é a MESMA compilação com os botões do ritmo zerados no dado (`LW_SANDBOX_PERF_NORHYTHM=1`: sem cronotipo, aprendizado, cônjuge, escuro, costume nem tempo de pé). As duas primeiras repetições de cada rodada aquecem o JIT; "rep. 5" é a estável.
| | base `ab996072` | agora | controle (botões zerados) |
|---|---|---|---|
| CPU µs/NPC-ciclo: mediana de 15 / mínimo / rep. 5 | 43,6 / 33,8 / 34,3 | 46,4 / 39,3 / 39,4 | 41,7 / 34,8 / 35,0 |
| KB/NPC-ciclo (mediana, estável) | 79,2 | 87,1 | 75,7 |
Atribuição: o controle volta ao nível da base (KB -4%, CPU +2%): o custo não está no código fixo do ritmo e sim no dia que o modelo faz viver (KB +10%, CPU +6% na mediana e +14% na rep. 5, ACIMA do teto de +3% do `compare-simulation-cost.sh`).
Um botão por vez zerado (KB): tempo de pé 77,9; pontos da cama (hábito, costume, cônjuge, escuro, cronotipo) 69,9; aprendizado 83,7; cronotipo 74,4; cônjuge 87,1. Não é aditivo. Não achei o alocador (falta perfil com `dotnet-trace`): fica aberto.
Feito na 17b: a olhada dos desejos só se repete se o dinheiro ou a casa mudou (`ReviewCache`); o cache das janelas usa o dia como chave sem acordar visto. Mundo grande não muda (sem bloco `rhythm`): 5,71 e 5,81 (base) contra 5,68 e 5,79 µs/NPC-tick na 17.

## Rodada 17b (revisão)
- Blocker 1: só sono longo (`minSleepHours`) mantido de pé por `tripReturnMin` é o acordar do dia (`PendingWokeMs`); a ida ao banheiro não move acordar, âncora nem `BedMin`; voltar à cama na mesma noite é o mesmo sono. Teste da ida ao banheiro (falha sem a regra).
- Blocker 2: `WakeMate` só acorda cônjuge descansado (`lightAbove`) e perto do próprio acordar (`withinMin`), nunca corpo conduzido (mesma regra para o jogador). Teste com controle.
- Playtest17 "não estava": `RunDue` rodava a entrevista de uma viagem antes do evento `a` (a ida); agora só roda quem ainda não saiu (`LeaveMs == 0`); `out1 || hired` restaurado. Playtest11: `AutoNote` repetia dois textos que se alternam e a eviction de avisos apagava o resto; dedupe de 20 min, 120 min restaurado. Visits272: `shipped > 0 && shipped < none` restaurado.
- `dark` do jornal de vagas (portão 0/1) saiu; `darkFactor` 0,05 (taxa). Habilidades das carreiras novas (Atendimento, Vigilância, Vendas); Marcos volta a 52/70/32 e o vigia passa com ele e com o controle de escritório.
- Item 7: a curva de partida usa o acordar esperado de cada um (`rhythm.startWakeHour` 5,9, o acordar do casal do dado). Com 7 ou 6 as sementes 280/281 do Playtest15 mudavam de trajetória; com 5,9 só a 281 ainda muda (ver pendências).
- Nits: poda do livro de quem morreu; o carregador recusa `retry.untilHour` e `applyOpenHour/applyCloseHour` pelo nome (teste); a doc de `PlaceHours` diz que o pedido espera o despacho da loja (`NextDeparture`); 12 h e 360 min do `Rhythm.cs` viraram calendário, `tripReturnMin` e `minSleepHours`.

## Rodada 17c
- Round16 03:00 (sementes 277 e 279): rastro hora a hora. Marcos de folga fica de pé de verdade (turno noturno); Helena era acordada pelo barulho dele e pelas idas ao banheiro da Marina (`WakeMate`), e `BackToSleep` só olhava `WantsBed`. Corrigido: `BackToSleep` e o candidato Sleep/Idle respeitam `RestedWake.StaysInBed`; o cônjuge só segura a soneca do outro por `wake.mateUpWithinMin`. O critério virou por estado (às 03:00, no escuro, quem está de pé em casa com outra pessoa acordada e nunca se deitou no escuro não entra na amostra), sem afrouxar o 95%.
- Playtest15 semente 281: a causa era o `WakeMate` (o Rafael acordava na ida da Marina ao banheiro e a manhã inteira se deslocava). Removido; sem mexer em `startWakeHour`.
- Ruído (item 5): `rhythm.noise` em dado, `Noise.Emit` só na emissão (começo do uso), mesma regra para todos. Quatro testes com controle (mesmo cômodo acorda o leve; o fundo no começo do sono não; parede/distância impedem; o ruído do jogador acorda um NPC). A TV (`watch`) caiu de 55 para 50 dB no dado para o vigia dormir o dia (o critério `>= 4 h` de diferença do café ficou como estava).
- Cochilo e acordar pendente: sono curto depois de pouco tempo de pé não vira "dormindo" no livro; o acordar pendente velho é lançado ao deitar de novo; `BedMin` é aprendido no lançamento.
- Custo (item 3): amostra de alocação por tipo + sondas por método: 90% dos bytes eram `PlayerGround.At` (pegada do prédio a cada célula). Cache por prédio (`DoorOf`, `MaterialAt`). Sandbox 3x5 (mediana): KB 79,2 / 7,9 / 7,6 e CPU 43,1 / 39,7 / 36,0 µs (base / agora / controle). Uma conta da cama por despertar em `OnWake`. AD-255.

## Rodada 17d
- Determinismo: a memória das metas (`ReviewCache`) saiu (lia só o estado canônico incompleto: carência, humor, momento, `Apply` que falha, `ReserveOf` com `nowMs`); a barreira barata do começo de `Goals` basta. As janelas do dia sem acordar visto partem do acordar ESPERADO de hoje (chave estável), não de "agora"; a chave inclui os turnos e as refeições. Teste: salvar no meio do dia, carregar e seguir dá o mesmo hash (5 casos) e as janelas não dependem da hora da primeira olhada (3 casos; sem a âncora estável 2 de 3 falham).
- Volta à cama: `wake.backToBedMin` (120): quem o barulho acordou e ainda está abaixo de `reBedBelow`, em casa, volta a dormir, de dia ou de noite (`RestedWake.LiesBackDown`, `PersonRhythm.InterruptedMs`); o passatempo (TV, sofá) não toma o lugar da cama. A TV voltou a 55 dB. Teste com controle (`backToBedMin = 0` deixa-o de pé de dia).
- Vigia: o total de sono do dia NÃO serve de medida (4 a 6,5 h por dia, o sono sobe 9/h e ele deita com ~55; com o caminho desligado deu o mesmo intervalo). A asserção de 6 h não foi mantida; no lugar, cada vez que o barulho o acorda cansado de dia ele volta em `backToBedMin`+30 min (com o caminho: todas as vezes; sem ele: 3 de 10 ficam de pé).
- Ruído: índice por prédio (`AliveNpcIndex.InsideOf`, observador de `Npc.Interior`); posição e cama vêm de `Interior`; o início do sono é `ActionStartedAtMs` (nada novo no livro); paredes contadas por cômodo na linha entre as células; corpo conduzido recebe a nota "acordou com o barulho". `DoorOf` sem `Position` não quebra. Pendente (issue do ruído): fontes contínuas, portas abertas/fechadas.
- `CareerSystem.RunDue`: de volta a rede de segurança das viagens (`LeaveMs > 0` e `InterviewAtMs + GraceHours` vencido).
- Custo (sandbox 3x5, mediana, base `ab996072`): 79,2 KB e 42,2 µs; agora 7,9 KB e 38,4 µs; botões do ritmo zerados 8,3 KB e 37,2 µs. Portões: verify (5432 unit), integração 608, cliente 865, lint, check-docs.

## Pendências e fragilidades (para o dono decidir, 17b)
- Round16 "todos deitados às 03:00": resolvido na 17c (ver abaixo): a causa era o barulho do cônjuge e a ida ao banheiro, não o relógio.
- Playtest17: causa raiz achada e corrigida (acima); sem pendência.
- A fisiologia do sandbox recupera sono rápido (`SleepRecoverPerHour 9`): a pessoa acorda descansada de madrugada; a `RestedWake` (#280) a segura na cama. Subir/baixar isso é decisão de dado e quebra Playtest7/Sandbox258.
- O sofá recuperava sono mais que a cama dava custo (relax `sleep` 6 -> 3 por hora, no dado).
- Playtest15 semente 281: resolvido na 17c (o `WakeMate` acordava o Rafael depois do banheiro; não era a fisiologia do sono).

## Mundo grande (C): plano de seguimento
1. Dar `needs` e `rhythm` ao mundo grande atrás de uma chave do cenário (os goldens só mudam com ela ligada).
2. Trocar os `RoutineSlots` de sono/convívio por `Rhythm.WakeTargetMs`/`WantsBed` quando `Rhythm.Applies`, medindo custo por NPC-tick (`--pop 300`) antes e depois.
3. Levar `StreetRules.OutingFromHour/UntilHour` para a cláusula `dark` e a luz do motor.
4. Regravar os goldens do mundo grande uma vez, com AD em `docs/decisions-log.md` e a medição.
