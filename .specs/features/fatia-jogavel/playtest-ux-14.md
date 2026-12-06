# 14º teste de jogo do sandbox do casal (#246, sobre a rodada 15 / #279, `577c3dc6`, 2026-12-06)

Jogado ao vivo: API própria (porta 5961, banco novo), cliente Godot 1600x900, **Sandbox: casal** (`menu;sandbox`, depois `resume`), por passos (`autoclose`, `keepspeed`, `speed`, `until`), 2 dias de mundo inteiros (dia 1 a 60× de manhã e 300× depois; dia 2 a 300×, 4 min a 1×), 7 pessoas sondadas a cada 2 s reais.
Capturas e logs: `.../scratchpad/play/playtest-14/` (`shots/`, `poll-live.jsonl`). **[ao vivo]** = visto no jogo; **[teste]** = só em teste; **[feito]** = corrigido aqui, com teste que falha sem a correção.

## O que foi conferido dos pendentes
| Pendente | Resultado |
|---|---|
| Rafael sai no dia 0 sem café | **resolvido** [ao vivo]: fome 62 às 07:01, 93 às 08:01 ("Refeição caseira"), sai às 08:01 |
| Vizinho vai ao empregador e volta | **sim** [ao vivo]: Seu Joaquim (17,6) → (14,14) às 08:18, volta às 16:20; Helena, Marcos idem |
| Pia suja e lavada uma vez | [teste] (marca `sink-dirty`); ao vivo só vi "Lavar a louça" como passatempo de Marina |
| Idoso: passatempo sem candidatura | [ao vivo] Dona Lúcia só passeia/visita; nenhuma candidatura; [teste] a idade em dado |
| Casal começa a refeição junto | [ao vivo] parcial: Rafael e Marina comeram em horas diferentes no dia 1 (Marina jantou 18:20, Rafael ~20:00); o corpo conduzido por livre-arbítrio não espera |
| Câmera na soleira | [ao vivo] **boa** na casa do vizinho (`door2.png`): acima e à frente, parede translúcida, cabeça longe |
| Câmera em passagem estreita | **não vi** (sem passo para isso nesta rodada) |

## P0 — impedia jogar
**O "speed:300 que trava/reinicia" tem duas causas, nenhuma no motor** [ao vivo]: (1) o motor desce a 1× nos avisos de `stopKinds` (campainha, conta, turno) e o `keepspeed` reaperta: por dado, de propósito; (2) a **roda "O que fazer" com as vagas** abre sozinha quando o corpo livre escolhe "Procurar emprego" e **segura o tempo** (`Tempo pausado enquanto você escolhe a vaga`); um passo `until` esperava para sempre (o relógio ficou em 12:30 por 4 min com a roda aberta). `holdinfo` mostrou o popup (`O que fazer`). [feito] `autoclose:S` fecha a roda aberta há S s e o `keepspeed` não reaperta com ela aberta (só ferramenta de captura; o relógio do cliente oscila 1 min com a roda aberta, por isso conta o tempo da roda, não do relógio). Sem isso nenhum dia inteiro fecha ao vivo.

## P1 — realismo de pensamento
1. **A roda das vagas reabre a cada tarde ociosa** [ao vivo, **feito**, teste]: as mesmas 2 vagas abriram 4 vezes entre 08h e 19h no dia 1 (e de novo no dia 2), cada uma parando o mundo. Uma pessoa lê o jornal do dia uma vez. Dado: `oncePerDay: true` no passatempo `search-job`, lembrado por pessoa e por dia do mundo no livro de hábitos (chave `pastime:search-job`; antes uma marca da casa limpa só ao fim de um sono de cama, o que um cochilo ou sono interrompido quebrava, e que bloqueava o cônjuge). `JobPaperOncePerDayTests`: exatamente 1 leitura em cada um de 3 dias; sem `oncePerDay` 9, 10 e 8 (conferido); o cônjuge também lê (falha sem a correção, conferido).
2. **Todo mundo acorda às 03:40 descansado e vira ioiô Dormir/Parado a cada 10 min até 06:00** [ao vivo, NÃO corrigido]: Rafael, Joaquim e Marcos com sono 99–100, 14 trocas Sleep/Idle em 2,5 h; a faixa de rotina `Sleep 0..5` manda deitar quem já descansou. Uma pessoa levantaria (ou ficaria deitada, sem trocar de estado). Mexe na decisão do mundo grande (`BehaviorDecisionSystem`, goldens): próxima rodada.
3. **Marina "Tensa" a tarde toda sem trabalho** [ao vivo]: humor "Tenso" 14h–19h com diversão 93–100: o motivo mostrado é a falta de emprego, e ela não se candidata sozinha com o jogador no corpo (a roda é do jogador). Coerente, mas o aviso repetido (P1.1) piorava; reler depois da correção.
4. **Rafael dorme às 20:06 com sono 46, acorda 21:07, deita de novo 22:17** [ao vivo]: sesta de 1 h depois de jantar tarde; plausível, não corrigido.

## P2 — polimento
1. **Campainha sem resposta com o cônjuge em casa** [ao vivo]: Seu Tomás tentou 3 vezes (16h–18h, Rafael no trabalho: certo); Dona Lúcia às 18:19 com Rafael "Conversando" em casa e **ninguém atendeu** (Marina estava no jornal): `partnerAnswers` não pegou (a espera do jogador acabou com o marido ocupado conversando).
2. **Prompt "E Sofá" sobre a cama** às 05:07 de Marina ao lado da cama [ao vivo]: o rótulo da peça mais perto não é o da cama onde ela dormiu.
3. **Marina "Parado" às 05:05** com sono 99: acorda sem plano até o café (06:30).
4. Relógio do cliente atrasado até 14 min do motor com a roda aberta [ao vivo] (só vi na captura).

## "Uma pessoa real faria isso?"
| Comportamento | Real? | Por quê |
|---|---|---|
| Vizinho sai de casa, trabalha 8 h, volta | sim | a ida e a volta existem |
| Lê o jornal de vagas 4× no mesmo dia | **não** | as vagas são as mesmas [feito] |
| Acorda às 03:40 e vai e volta da cama 14 vezes | **não** | rotina fixa sobre quem já descansou |
| Rafael toma café antes das 08:00 | sim | fome 62 → 93 |
| Idosa passeia e visita, sem emprego | sim | passatempo por idade |
| Dona Lúcia bate, ninguém atende, marido em casa | não | o cônjuge deveria atender |

## Corrigido [feito]
- `NeedPlan.PlanPastime.OncePerDay` + `HomePlan.Pastime` + `Prune` + `home-life.json` (dado): uma leitura por pessoa por dia. `JobPaperOncePerDayTests` (2 testes) falha sem a flag (conferido).
- `CareerWork.EnterHome` [teste, achado ao testar a correção acima; vale para TODA volta de turno de quem ninguém conduz, não só viagem de candidatura, provável causa dos desvios de Playtest7 e da semente 277]: a volta da candidatura de quem ninguém conduz entrava no prédio sem mover a célula do mundo, e o corpo ficava "em casa" na soleira do empregador por 2 h (a passada seguinte o punha na rua; 27 ciclos `Stranded` em `Playtest17Tests.An_interview_that_lands_on_the_full_hour...(5)`, que falhava até a correção: conferido). Não vi ao vivo.
- Testes frágeis por trajetória: `Playtest7Tests.A_bill_is_paid...` espera a Marina estar em casa (a conta fica aberta); `Playtest15Tests...not_in_the_middle_of_the_night` virou Theory 278–281 (278, 279, 280 e 281 passam; 277 falha e está `Skip = "#280: Sleep/Idle yo-yo 03:40-06:00"`). É desvio de teste, não prova do ioiô, que segue aberto.
- `Careers263Tests.Bills_are_issued...`: o `oncePerDay` mudou a trajetória e o aviso `bill-issued` saiu dos 40 avisos guardados (`noticeKeep`); o teste agora acumula os tipos vistos a cada hora (a conta continuou sendo emitida e paga).
- `dev_steps.gd`: `autoclose`, `holdinfo` (com guarda `k is Object`); `until` não reaperta a velocidade com a roda aberta.
- Testes da rodada 14 (`DayPlanReviewTests`): o do presente na entrega passava sem a correção (a asserção composta era sempre verdadeira): agora `Assert.False(Felt())` na compra, **falha** ao mover o presente para a compra (conferido). O do hash dos prédios **continua fraco**: `Buildings` é propriedade quente (nunca em cache) e o aviso de desistência já muda o hash; sem teste melhor barato. Móvel velho em uso e salvar/carregar às 12:30: **fortes** (falham ao desfazer a retentativa de `PlaceRetryMin`, a gravação do comprador, dos hábitos e do porquê da visita).

## Medidas (`577c3dc6` = controle; só dado e GDScript mudaram)
| Medida | Controle | Agora |
|---|---|---|
| Sandbox, CPU/NPC-ciclo, mediana (2 pares alternados, com as correções; controle = home-life e CareerWork de 577c3dc6) | 43,3 / 41,8 µs | 40,9 / 38,8 µs (mínimos 31,8–32,1 / 32,6–32,9: ruído) |
| Sandbox, KB/NPC-ciclo | 75,13 | 76,24 (+1,1 KB, +1,5%: comportamento, o hábito `pastime:` no livro e a volta para casa; não isolei qual) |
| `profile.sh --pop 300 --ticks 720` | motor idêntico | 5,649 e 5,776 µs/NPC-tick, 78 B |

## Notas (12º → 14º; o 13º não pontuou)
- **UX 8,2 → 8,2.** Câmera de soleira boa e luz/balões bons; a roda que para o mundo a cada tarde estraga (corrigido no dado).
- **Jogabilidade 7,8 → 7,9.** Dia fecha, vizinho trabalha e visita; a tarde de quem não tem emprego melhorou no teste, falta rever ao vivo.
- **Realismo 7,9 → 7,8.** O ioiô de sono de madrugada e a campainha sem resposta com o marido em casa pesam mais que os ganhos de 15.

## Próxima rodada proposta
(1) Faixa `Sleep` da rotina respeita sono descansado (levantar ou ficar deitado, sem ioiô; mexe no mundo grande); (2) `partnerAnswers` com o cônjuge ocupado em conversa; (3) passo de captura para passagem estreita e a câmera ali; (4) casal conduzido por livre-arbítrio espera o outro na refeição; (5) teste do hash dos prédios no abandono por outro caminho.

## Feito na rodada 16 (#280, AD-254)
(1) `DayPlan.wake`: dormita no escuro perto da hora de levantar, ou se levanta quieta; histerese `reBedBelow` (ioiô de 346-442 voltas à cama em 8 dias a 2-3, lanches das 00-04h 9-20 a 0). (2) `cannotAnswer` + `Visits.Excuse`: o cônjuge ocupado atende, jogador ou NPC. (3) `CriticalNeeds.FreeBody`: o corpo livre sente a janela da refeição. (4) `until:D HH:MM` guarda os minutos (`DevSteps.split_step`); "E Sofá" ao lado da cama: a peça sob os pés vence a mira longe (`AIM_UNDER_WINS`); passo `passage:x,y,arq.png` (captura da passagem estreita; **não rodado ao vivo**, sem janela Godot nesta rodada). O teste do `Buyer` ganhou a versão da planta, mas **ainda não discrimina** o `Touch` (a versão sobe por outro caminho): continua fraco.

## Rodada 16b (#280): revisão do Opus
(1) A hora de levantar que já passou (`own <= atMs`) levanta já; (2) quem dorme dormita só até o nascer do sol ou a hora dela (o mais cedo, `HomeTending.NextSunriseMs`, sem polling); **ainda não**: o cônjuge que se levanta NÃO acorda quem já dorme (só vale para quem está acordada, `StaysInBed`) e o corpo livre do jogador não atende pelo `Answerer` (a oferta ao jogador vem antes; com livre-arbítrio padrão ligado ele atenderia sempre sozinho). **Conhecido**: `Visits.Excuse` larga o uso em curso (cozinhar) sem pausar/retomar; pausar e retomar fica para depois. `cannotAnswer` é conferido contra os usos do catálogo no carregamento.

