# 12º teste de jogo de UX do sandbox do casal (#246, depois da #277 plano do dia e do carro #276, 2026-12-05)

Jogado no build de `044114df` (+ o ajuste de teste daqui): API própria (porta 5953), cliente Godot 1600x900, **Sandbox: casal**, por passos (`menu;sandbox`, `resume`, `until`, `speed:300`), um só mundo por 66 dias de mundo.
Capturas e logs em `/private/tmp/claude-501/-Users-aoliveira-Desktop-Projects-LivingWorld/7392251a-1ec6-4bf2-8382-62ad34632fdc/scratchpad/play/playtest-12/` (`shots/`, `poll-live.jsonl` com as 7 pessoas a cada 2 s reais).
**[ao vivo]** = visto no jogo; **[teste]** = só em teste de unidade; **[feito]** = corrigido aqui, com teste.

## O que foi jogado
- **Dia 1 e dia 2 inteiros** [ao vivo, 300× e 60× à tarde]: Marina conduzida em livre-arbítrio (sem emprego; não li o Jornal), Rafael empregado. Campainha, contas, compras, luz e sono vistos pelo cliente e pela ficha.
- **Salto de admin 30 dias com o corpo conduzido** [ao vivo]: 12 saltos de 8 s (dia 2 ao 34), Godot aberto com Marina conduzida. **Sem corpo**: 12 saltos de 8 s (dia 34 ao 66), sessão solta.
- **Esc** [ao vivo]: corpo (5,5; 9,5) igual antes, com a pausa aberta e depois. **Carro**: `carview` e `homecmd:drive:shop`.
- **Teste do cliente**: `test_the_button_creates_...` 10× isolado, 8× com duas suítes em paralelo e 4 suítes inteiras: 0 falhas (não reproduzi).
- Não vi ao vivo: "Mandar embora" e "Receber" (ninguém atendia a porta: eu não respondia), banheira, a câmera de soleira.

## P0 — impedia jogar
Nenhum no casal. O mundo ficou parado 4 min com o menu Pausa aberto sozinho (provável Esc do dono na janela); aberto, `until` esperou: não é defeito.

## P1 — estraga a experiência (realismo de pensamento)
1. **Vizinho vira boneco parado e morre, sob salto** [teste + ao vivo, NÃO corrigido]: Seu Joaquim (Mercado) ficou 10 dias com sono 0 e saúde 10 (dia 24 a 36 ao vivo; saúde 36 sem corpo, 10 com corpo, em teste). Reprodução: `Playtest13Tests.Couple(body:true, 7, 275)` por 34 dias. O estado fica `Idle` com intenção `Socialize -> (5,16)` "Active" por dias e a posição anda 1 célula por dia (17,5 a 17,2); o `RestPlace` é a casa (17,6) e nada o acorda para dormir. Hipótese: intenção de conversa velha que nunca é reavaliada com sono 0 fora do passo de hora. Vai para a #257.
2. **Vizinho de ofício comum perde 2 de saúde por hora no trabalho** [teste, NÃO corrigido]: `Work` genérico (Mercado, Loja) não tem pausa nem antecipação: sai de casa com bexiga 36, chega a 0 no turno e a saúde cai 2/h (vira 86, 72, 60 em dias). O casal não sofre: as carreiras têm `breaks` e `anticipate`. Dado/código da #277 não cobre `Work` sem carreira.
3. **Marina sem emprego fica parada 6,5 h em casa** [ao vivo]: de 12:25 a 19:05 (dia 2) na mesma célula, diversão 70 para 55, humor "Tenso" 40. Só age ao cruzar a linha de lazer (30). Uma pessoa pegaria a TV, ligaria para alguém ou procuraria emprego. Sem emprego e sem o Jornal, ela não busca vaga sozinha com o jogador em cena (sem corpo conduzido, achou emprego no dia 35).
4. **Dinheiro sem destino** [ao vivo]: sem corpo, Rafael junta R$ 6,5 mil e Marina R$ 2,5 mil, sem comprar nada de dia 34 a 66 (o rol de 5 itens esgotou no dia 16). Contas pagas só da carteira de cada um: Marina chegou a R$ 0 com o marido a R$ 2,9 mil.

## P2 — polimento
1. **Campainha sem resposta** [ao vivo]: 6 visitas insistentes (Tomás 3 vezes, Lúcia, Marcos, Joaquim: o "insiste" funciona) e todas "ninguém atendeu a porta" com Rafael em casa; o aviso vai ao jogador e, se ele não responde em `ringWaitMin`, ninguém atende. O parceiro deveria atender ao fim da espera.
2. **Fome cai a 6,5/h dormindo**: Rafael acordou às 04:43 com fome 30 e voltou a dormir 05:14 a 05:47 (3 ciclos sono/acordado em 1 h, antes do turno das 08:06). Taxa do sono é do cenário inteiro.
3. **Carro parado na loja cobre 6 células de prédio** [ao vivo]: `carview` mostra 0 na casa (8,5;12,5) e 6 no `shopFront` (15,5;13,5), rua de 1 célula (1,5 m) para um carro de 1,8 m: o carro atravessa a fachada do Mercado.
4. **Casal come separado**: Rafael jantou às 18:02, Marina às 19:15 (sem refeição conjunta); a conversa só aparece como ação `Socialize` de Rafael.
5. **Café da manhã fica de fora** com fome 80+ (o início sandbox enche as barras: `below 72`): Marina só tomou café no dia 2 às 06:07.

## "Uma pessoa real faria isso?"
| Comportamento | Real? | Por quê |
|---|---|---|
| Rafael sai às 08:01 com fome 93 e almoça no trabalho às 13:00 | sim | a antecipação e as pausas funcionam |
| Rafael compra Quadro (15) e Planta (11) "para Marina" | sim | motivo dito no aviso, com reserva de R$ 150 |
| Jantar às 18:00–19:30, ceia antes de deitar, banho e vaso antes da cama | sim | hábito por hora, não por barra |
| Marina deita às 22:14 e acorda às 05:25 sem emprego | sim | noite de 7 h |
| Passeio ioiô Travel/Idle a cada 10 min | **sumiu** | 0 viagens do casal em 2 dias (era a queixa do 11º teste) |
| Marina parada 6,5 h à tarde na cozinha | não | sem plano de lazer nem busca de emprego; age só na linha 30 |
| Seu Joaquim sem dormir 10 dias | não | morre de sono com saúde 10 |
| Vizinho bate 3 vezes no dia, desiste e volta noutro dia | sim | o "insiste" é real; a espera, não |
| Ninguém atende com o marido em casa | não | o parceiro deixa o jogador responder só |
| Rafael acorda às 04:43 com fome 30 | não | metabolismo do sono igual ao da vigília |
| R$ 6,5 mil parados, esposa com R$ 0 | não | carteiras separadas, sem metas novas |

## Corrigido [feito]
- `test_sandbox.gd`: o teste do botão esperava num `while not fired` sem limite e com consulta de tempo real de 0,25 s (`poll_seconds`). Agora o wizard do teste usa `poll_seconds = 0` (como `test_main_menu`) e o laço tem teto de 600 quadros com mensagem (`check(fired, ...)`). **Não reproduzi a falha** (22 execuções); a causa provável é o teto de 60 s por teste sob carga. Sem outro defeito P0/P1 pequeno: os P1 acima mexem no motor da #277 (`HomePlan`) ou no laço de decisão e ficam para a #257.

## Medidas (sem regressão: o motor e o cliente são os de `044114df`; só mudou um teste GDScript)
Motor `profile.sh --pop 300 --ticks 720`: 5,570 e 5,611 µs/NPC-tick, 78 B/NPC-tick (base histórica 5,4–5,7). Cliente `stress:500` sem `city`: 116,2/114,3/114,4 FPS (com `city` 91,7/92,0/86,5: a cena é outra, o monitor chegou a 93). Casa aberta `fps:5`: 122,1 e 119,8 (pior quadro 9,5 ms). Tick do sandbox: não medido à parte (sem mudança de motor).

## Notas (11º → 12º teste)
- **UX 8,1 → 8,2.** Esc não move ninguém; sem trancos; falta responder à campainha e a câmera de soleira não foi vista.
- **Jogabilidade 7,7 → 7,8.** Dia fecha (café, TV, banho, jantar, cama) e o vizinho insiste; a tarde de quem não tem emprego é vazia.
- **Realismo 7,6 → 7,9.** Casal come e se prepara por hora, compra com motivo, o ioiô acabou; vizinhos morrem em salto e o dinheiro não circula.

## Veredito estrito
**Casal: quase.** Pela primeira vez rotina de refeição, antecipação e compra parecem de gente. **Mundo: não.** Um vizinho morre de sono em dias e outro de bexiga cheia no trabalho (P1.1 e P1.2), e a tarde sem emprego é uma estátua (P1.3). Antes do "nível The Sims aceitável": (1) acordar quem tem necessidade crítica com intenção velha; (2) pausa e antecipação para `Work` sem carreira; (3) lazer e busca de vaga pelo plano do dia; (4) parceiro atende a porta; (5) casa com carteira comum e metas novas.

## Ao vivo vs só teste
Ao vivo: dias 1 e 2, salto de 60 dias, Esc, `drive:shop`, `stress`/`fps`. Só teste: a causa dos vizinhos (sonda temporária, removida), o teste do botão. Gates: ver o relatório da entrega.
