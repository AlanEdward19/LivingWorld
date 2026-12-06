# 15º teste de jogo do sandbox do casal (#246, sobre a rodada 17 / #281, `78fcfe93`, 2026-12-06)

Jogado ao vivo: API própria (porta 5971, banco novo, semente 252 do cenário), cliente Godot 1600x900, **Sandbox: casal** (`menu;sandbox`, depois `resume`), 300× com `autoclose`/`keepspeed`/`until:D HH:MM` a cada 2 h, **3 dias de mundo inteiros** (dia 1 07:00 a dia 4 00:05), 7 pessoas sondadas a cada 1–2 s reais (`needs`, `warnlog`, `balloons`, `career`, capturas).
Marina esteve **conduzida** (livre-arbítrio ligado, sem ordens: o jogador só lê) e as outras seis **livres**; sondas de motor em teste (`Probe15Tests`, local, não entra) para a causa de cada achado. Capturas e logs: `.../scratchpad/play/playtest-15/` (`shots/`, `poll-live.jsonl`, `godot-A.log`, `godot-B.log`).
**[ao vivo]** = visto no jogo; **[teste]** = só em teste; **[feito]** = corrigido aqui, com teste que falha sem a correção (conferido desligando a correção).

## O que foi conferido
| Pergunta | Resultado |
|---|---|
| As três casas têm dias diferentes? | **em parte** [ao vivo]: Rafael escritório 08:01–17:04; Helena escola 07:04–14:05; Marcos vigia 21:00–06:04; Joaquim mercado 07:00–20:00; **Tomás nunca sai** (P1-1); Lúcia e Marina em casa |
| Vigia dorme de dia sem ficar preso acordado? | **sim** [ao vivo]: dia 3 volta 06:04, toma o café, dorme 09:39–14:22 (4,7 h), barulho o acorda com sono 89, volta à cama 14:33–15:51, cochila 18:49–20:01 antes do turno (7,2 h de sono de dia); 1ª noite (sem turno ainda, dia 1 não é dia útil dele) dorme 23:10 como todos |
| Barulho acorda com crença? | **sim** [ao vivo]: Marina (sono 100, 05:11) acordou com a louça do Rafael; Marcos acordou às 14:22 quando Helena voltou e tomou banho; nenhum acordou à toa em sono fundo |
| Refeição, cama e visita parecem gente? | **em parte**: cama do casal 22:11–23:05 (não juntos por regra), jantar e banho em ordem, "Deitar juntos" do Marcos/Helena às 16:58; **mas** Rafael compra algo todo dia às 17:10 na volta (fogão, planta, quadro) |
| Resta hora fixa? | só as de dado documentadas (`day-plan.md`): turno, loja, `billHour`; nenhuma janela global nova de pessoa vista |
| Vaga, entrevista e horário de loja coerentes? | **sim**, com dois defeitos corrigidos (P2-1 e P2-2): candidatura às 09:17, contratada 09:25 no escritório aberto 08–17 |
| A tela explica o que e por quê? | **em parte**: balão, humor ("Banho tomado +2 · 2 h") e avisos bons; aviso do barulho não dizia de quem [feito]; balão velho de Tomás (P2-4) |

## P1 — realismo
1. **Seu Tomás (Loja de móveis) e Seu Joaquim (Mercado) vivem fora do sistema de carreiras** [ao vivo, NÃO corrigido]: Tomás tem emprego e a loja abre 09–20 seg–sáb, mas fica **em casa os 3 dias** (TV, sofá, "Esperando à porta"); a profissão 3 não tem faixa de `Work` em `RoutineSlots` (só a 2). Joaquim trabalha **13 h seguidas** (dia 2 07:04–20:19; dia 3 07:00–20:01; dia 1 só 8 h) sem pausa nem fome. **Nenhum dos dois recebe**: dinheiro 120 nos 3 dias (Rafael +72/dia, Helena +47) e as casas deles não têm contas. O jogador vê a loja que entrega os móveis tocada por um homem que nunca está lá. Consertar é migrar os dois para `CareerStart` (cargos `vendas` e `caixa`, hoje as vagas do jornal da Marina) e reescrever os testes que contam as vagas: grande demais para a rodada. Proposta de issue abaixo.

## P2
1. **Helena faltou ao 1º turno do mundo** [ao vivo + teste, **feito** `d41c66f3`]: turno 08:00, sai às 07:00, mundo começa 07:00: a primeira passada horária é a das 08:00 e o NPC só saía em `hod == leave`: "Faltou ao trabalho (1 de 3)" às 09:00, `absences 1` na ficha, a 2 faltas da demissão. Agora janela `[sai, começo]`. `Round18Tests` falha sem ela (conferido).
2. **Quem é contratado depois da hora de sair leva falta no mesmo dia** [teste, achado ao escrever 1, **feito** `d41c66f3`]: a Marina (candidatura livre, contratada 09:25, turno 09:00, sai 08:00) levava "Faltou" às 10:00 sem ter trabalhado um dia. Contratação com `announce` depois da hora de sair marca o turno de hoje como passado. Teste falha sem a correção (conferido).
3. **Dona Lúcia ficou 4,5 h dentro da casa do casal** [ao vivo, NÃO reproduzido]: dia 2, 07:36 a 12:10, usa a pia e a TV de lá e "bate papo" com a Marina; estada do dado = 40 min; sem aviso de campainha para o jogador (quem a recebeu foi o Rafael, que saiu às 08:01 com ela dentro). Hipótese: `Depart` do turno do anfitrião para a conversa (`SocialInteractions.Stop`) e leva o corpo-tarefa da visita junto, e o evento `inside` (`Visits.Step`) vira sem efeito. Com 100 h livres (`Probe15Tests`) a mesma visita dura ~20 min: precisa de teste dirigido (anfitrião sai no meio da estada).
4. **Balão velho no cliente** [ao vivo, NÃO corrigido]: `balloons` mostrou "Seu Tomás: Esperando à porta" nas quatro leituras de 10:00 a 16:00 do dia 2; o motor o tinha em casa vendo TV desde as 09:37. O nó de quem saiu de perto não limpa o último texto. Só o cliente.
5. **Todos acordam descansados de madrugada e ficam de pé no escuro** [ao vivo, NÃO corrigido]: Tomás 03:50, Joaquim 04:04–04:35, Rafael 04:51, Marina 05:11, com sono 100 depois de 6–7,5 h (recupera 9/h, dado `SleepRecoverPerHour`). Tomam banho e ligam a TV às 04:40: é o ruído que acorda o cônjuge (a louça do Rafael, 05:11). Sem ioiô (o de 14 sumiu), mas não é um sono de gente de 7–8 h. É decisão de dado que quebra `Playtest7`/`Sandbox258`: issue.

## P3
1. **O aviso do barulho não dizia de quem** [ao vivo, **feito**]: "Marina acordou com o barulho: Lavar a louça." Agora "…com o barulho de Rafael: Lavar a louça." (`texts.noiseWoke` com `{by}`; `noiseWokeAnon` sem autor). Teste falha com o texto antigo (conferido).
2. **Visita às 05:39, no escuro** [ao vivo]: Seu Joaquim tocou na casa do casal antes do nascer do sol e antes de ir ao turno; o escuro é só taxa (`darkFactor`, mole por desenho) e o visitante não pesa se o anfitrião acabou de acordar.
3. **Compra todo dia às 17:10** [ao vivo]: três dias seguidos, na volta do turno (acordado há 600 min no relógio dele): pelo estado, mas repetitivo; uma pessoa compra por falta, não por rotina.
4. **Prompt "E Sair · Porta" com Marina dormindo na cama** (`A-d2-0400.png`) e "Parado" sem pensamento por até 1,5 h (`thought` nulo: Marina 126 de 587 leituras ociosas, Tomás 122 de 516).
5. Jogo parado pela roda de vagas (`Tempo pausado enquanto você escolhe a vaga`) uma vez por dia, por desenho; `autoclose` a fecha.

## "Uma pessoa real faria isso?"
| Comportamento | Real? | Por quê |
|---|---|---|
| Vigia cochila antes do turno e dorme de dia em 3 blocos | sim | 7,2 h somadas, barulho o acorda e ele volta |
| Lojista empregado nunca vai à loja | **não** | P1-1 |
| 13 h seguidas no mercado, sem pagamento | **não** | P1-1 |
| Acorda 03:50 descansado e liga a TV | **não** | P2-5 |
| Visitar vizinho às 05:39 | **não** | P3-2 |
| Professora some no primeiro turno por ser 07:00 | não | P2-1 [feito] |

## Medidas (engine tocado: `CareerSystem`, `CareerWork.Hire`, `Noise`/`HomePlan` texto)
Sandbox (`SandboxTickCostHarness`, base `78fcfe93` x agora, alternado, 3 rodadas x 5): CPU mediana us/NPC-ciclo base 40,39 / 41,53 / 38,96; agora 40,23 / 39,57 / 40,88 (sem regressao, dentro do ruido); memoria 7,92 -> 8,07 KB/NPC-ciclo (+0,15 KB: o texto do aviso do barulho agora leva o autor; so quando alguem acorda).
Mundo grande `profile.sh --pop 300 --ticks 720`: 5,80 us e 83 B por NPC-tick (referencia 5,8 us / 78 B; sem carreiras o `CareerSystem` quase nao roda ali).

## Notas (14 → 15)
- **UX 8,2 → 8,1**: balão velho e prompt sobre a cama, compensados pelo aviso do barulho agora com autor e a roda diária controlada.
- **Jogabilidade 7,9 → 7,9**: o dia fecha (dormir, comer, trabalhar, visitas), sem ioiô; duas casas ainda não vivem o emprego.
- **Realismo 7,8 → 8,0**: horário por lugar e ritmo por estado se veem (vigia, Helena, café depois do turno); ainda pesam Tomás/Joaquim, a madrugada de pé e a visita de 4,5 h.

## Propostas de issue (o dono abre)
1. **Vizinhos Tomás e Joaquim sem carreira nem pagamento**: migrar para `CareerStart` (`vendas`/`caixa`, turnos do dado), tirar a faixa `RoutineSlots` do sandbox, abrir as contas das casas e atualizar os testes que contam vagas (`JobPaper*`, `Careers263`).
2. **Visita de Dona Lúcia dura 4,5 h quando o anfitrião sai para o turno**: teste dirigido (anfitrião parte no meio da estada) e fim da estada pelo estado.
3. **Balão de quem saiu da vista fica com o último texto** (cliente `world_view`/`npc_node`: limpar ou esconder após o NPC sair do alcance).
4. **Sono do sandbox: acordar às 03:50 com sono 100**: rever `SleepRecoverPerHour` e a barra de partida (decisão de dado; rebasear Playtest7/Sandbox258).
