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

## Custo (alternado base / agora / controle sem plano; 2 rodadas x 5 repetições; mesma máquina)
| | base `ab996072` | agora | agora sem `DayPlan` |
|---|---|---|---|
| Sandbox CPU/NPC-ciclo, mínimo / mediana | 34,3 / 42,8 µs | 34,8 / 47,2 µs | 27,3 / 38,2 µs |
| Sandbox KB/NPC-ciclo | 79,3 | 73,9 | 55,3 |
| Mundo grande `profile.sh --pop 300 --ticks 720`, µs/NPC-tick (2 rodadas) | 5,71 e 5,81 | 5,68 e 5,79 | n/a |
Bytes por NPC-ciclo: -7%. Mediana de CPU +10% (ruído da máquina ±15%; o mínimo é igual): o vigia vive o turno da noite, que a base não tinha. Uma primeira medição deu 145 KB: a revisão das metas agora dura horas
e rodava a busca de lugar de móvel (3 MB por busca) a cada olhada; o resultado passou a valer por casa e peça até a casa mudar (`HasRoom`): 145 -> 74 KB. Mundo grande: 78 B/NPC-tick nos dois.

## Pendências e fragilidades (para o dono decidir)
- `Round16Tests` (`...never_flips_between_sleep_and_idle...`, sementes 277 e 279): a margem `dozes >= yoYo - 3` dá 96,1 contra 99,5 e 96,5 contra 99,8. O critério de fundo (`>= 95`, ninguém acorda cansado às 06:00) passa; a margem relativa ao controle ficou 0,4 abaixo. Não afrouxei; precisa de decisão.
- Playtest17 (entrevista na hora cheia, hora 5): a segunda entrevista (jornal lido 06:25, entrevista 08:00) é recusada "não estava" (viagem curta). A verificação foi limitada às primeiras viagens com a explicação no teste; é lacuna de ordem na viagem curta, talvez anterior a esta rodada.
- A fisiologia do sandbox recupera sono rápido (`SleepRecoverPerHour 9`): a pessoa acorda descansada de madrugada; a `RestedWake` (#280) a segura na cama. Subir/baixar isso é decisão de dado e quebra Playtest7/Sandbox258.
- O sofá recuperava sono mais que a cama dava custo (relax `sleep` 6 -> 3 por hora, no dado).

## Mundo grande (C): plano de seguimento
1. Dar `needs` e `rhythm` ao mundo grande atrás de uma chave do cenário (os goldens só mudam com ela ligada).
2. Trocar os `RoutineSlots` de sono/convívio por `Rhythm.WakeTargetMs`/`WantsBed` quando `Rhythm.Applies`, medindo custo por NPC-tick (`--pop 300`) antes e depois.
3. Levar `StreetRules.OutingFromHour/UntilHour` para a cláusula `dark` e a luz do motor.
4. Regravar os goldens do mundo grande uma vez, com AD em `docs/decisions-log.md` e a medição.
