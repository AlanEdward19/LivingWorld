# 10º teste de jogo de UX do sandbox do casal (#246, depois da rodada 11 / #274, 2026-11-29)

Jogado no build de `bbadde60` (+ as duas correções daqui): API própria (porta 5910), cliente Godot 1600x900, **Sandbox: casal**, por passos (`--steps`, `resume`), mundos novos e o mesmo mundo por ~56 dias de mundo.
Dia 1 inteiro e dia 2 inteiro ao vivo; dias 3 a 56 só com salto de admin (`/simulation/accelerate`) e sondas por HTTP. Capturas em
`/private/tmp/claude-501/-Users-aoliveira-Desktop-Projects-LivingWorld/7392251a-1ec6-4bf2-8382-62ad34632fdc/scratchpad/play/playtest-10/` (`a*`, `b*`, `c*`, `d*`, `e*`).
**[feito]** = corrigido aqui, com teste que falha sem a correção. **[ao vivo]** = visto no jogo; **[teste]** = só em teste de unidade.

## O que foi jogado
- **Dia 1** [ao vivo]: 120 de dinheiro por pessoa no cartão; ampliar o banheiro para o oeste (12) e a banheira (45 + entrega 3, "chega hoje às 08:30", `autoplace`) sobram 48 do dia 1; Jornal, candidatura,
  contratada (Monitor escolar); a luz acendeu sozinha às 19:19 (dusk, 18,7 de pôr do sol) nos dois abajures, o visitante (Seu Joaquim) apareceu com a casa acesa e esperou na porta; recebido, "Marina bateu papo (+2)".
- **Dia 2** [ao vivo]: despertador (06:00), turno de Marina e de Rafael (G entre os dois, "Pular para a volta do turno"), contas do dia 4 (Água 24, IPTU 90, Luz 14), luz apagada pelo motor às 00:03 com todos dormindo.
- **Salto de admin** [ao vivo, corpo conduzido]: 10 saltos de 2 s (6,5 dias): os dois com saúde 100 e sono, fome e higiene longe de 0 o tempo todo (rodada 11 confirmada); depois 22 dias com Marina (livre) e 13 com Rafael.
- **Velocidades** 1×/10×/60×/300× (campainha e aviso descem a 1×), Continuar (`resume`) ~25 vezes, G, banheira, fila, humor, balões.

## P0 — impedia jogar como no The Sims
Nenhum novo. O corpo livre sob salto de admin (P1 do 9º teste) se cuida; a casa à noite acende sozinha.

## P1 — estraga a experiência
1. **Dormir por ordem do dado deitava o corpo no vão da porta** [feito, ao vivo + teste]: o sono põe a pose na âncora da casa e a cama só viria na passada horária da ocupação (até 59 min): Marina dormia em pé
   na porta do banheiro, com a barra parada e o balão "Dormindo" ali (`c5-a`). Agora a chegada à cama põe o corpo no quarto na hora (`ObjectUsage.Arrive`).
2. **"Chegou a hora marcada." ficava para sempre no topo** [feito, ao vivo + teste]: o motivo do despertar fica no motor; o aviso agora sai 8 s depois (dado do cliente, `wake_status_seconds`).
3. **Sob salto de admin o corpo livre falta ao turno em ~1 de cada 5 dias úteis** (aberto, ao vivo): Rafael foi demitido no dia 8 ("3 faltas seguidas", dias 4, 7 e 8); Marina teve faltas nos dias 10, 18, 22 e 31 (zerou ao
   voltar). A janela de saída é de 2 h hora cheia (`CareerSystem`) e o livre-arbítrio come/toma banho justo nelas. Não reproduzi em teste de unidade (3 semanas, sem demissão).
4. **Sem ninguém conectado, o admin acelerando mata o casal** (aberto, ao vivo + teste): sem corpo o passo fica de 1 h (`SimulationHost.Plan`): saúde 0 em 3 dias (dia 47 a 56: os dois a 0). Com `AcceleratedStepMs` também sem corpo
   (tentei, descartei) Marina ainda chega a saúde 0 nos dias 2 a 5: o NPC não conduzido não tem a rotina de deitar do corpo livre.
5. **O parceiro NPC sob passo curto vive com sono 15–50** [teste]: nunca dorme a noite inteira em 21 dias de salto (a saúde aguenta, 96).

## P2 — polimento
1. Humor "Tenso"/"Chateado" (nota 26–35) em Marina o dia todo com todas as barras acima de 36: a causa mostrada ("Diversão baixa (36%)") é só a menor barra, não o que pesa (a psique). Rafael idem às vezes.
2. **Cama premium encurta a noite**: de 7,2 h para 5,1 h (acorda de madrugada, `untilFull`); decisão de desenho: manter o tempo e pagar o ganho em humor.
3. Câmera de baixo da porta/passagem fica de cima a centímetros da cabeça (`c4-18h40`); na soleira da própria casa a câmera fica atrás da parede (`e1-18h50`).
4. Visitante e dona da casa em pé um dentro do outro/do chuveiro ao conversar no banheiro (`e2-visita-dentro`).
5. Economia: contas ~365 por semana (Água 225) contra 240 de Marina sozinha; sem Rafael empregado o casal fica sem dinheiro. 120 por pessoa não trivializa (ampliar + banheira = 72).
6. Prompt "E Sofá" dentro da banheira; "Fila: 1 Tomar banho de banheira" repete o uso em curso.

## Pendências da rodada 11 conferidas
- **Parceiro NPC não conduzido e a conta**: `PayBill` soma as carteiras da casa; com Marina livre a conta de 128 saiu da carteira de Rafael (447 a 319). Sem livre-arbítrio e sem jogador a conta fica aberta (multa, corte em 2 dias; teste de #274).
- **NPC livre vs motor na luz**: não brigam (`TryTend` só acende, `RoomLighting` só apaga). Nenhuma luz piscou nas capturas.
- **Passo de 5 min** não deixou o salto lento: 2 s reais = ~16 h de mundo.

## Notas (9º teste → 10º)
- **UX 7,9 → 8,0.** Luz, balão, "cansado", ampliar com os lados do motor e visita noturna legíveis; seguram a câmera estreita e o aviso de despertar (corrigido).
- **Jogabilidade 7,5 → 7,6.** A casa tem o que fazer (banheira, visita, emprego, contas), mas a rotina do corpo livre ainda custa o emprego sob salto, e o dia 1 de 120 funciona.
- **Realismo 7,8 → 7,8.** A luz e o corpo livre subiram; caem o NPC sem corpo morrendo no salto e o humor sem causa.

## Já é "nível The Sims aceitável"? **Ainda não.**
Uma tarde de The Sims não perde o emprego por um salto de tempo nem deixa o casal morrer sozinho; aqui sim, em salto de admin. Faltam: (1) corpo livre sempre a tempo do turno (saída por janela mais larga ou por evento);
(2) NPC sem corpo sobrevive ao passo longo (rotina de deitar também para o NPC); (3) humor com a causa real; (4) câmera sem passar de dentro da parede.

## Próximas prioridades
1. Faltas sob salto (P1.3). 2. Casal sem corpo no salto (P1.4/5). 3. Humor com causa da psique. 4. Cama premium: noite igual. 5. Câmera de passagem e visitante no chuveiro.

## Medidas (sem regressão)
Cliente `stress:500` (3 por rodada, 2 rodadas alternadas contra `bbadde60`): antes 116,4 / 116,0 / 115,8 e 115,5 / 116,1 / 115,2; depois 116,2 / 116,9 / 116,0 e 116,1 / 116,0 / 116,0 FPS. Casa aberta `fps:5`: 116,5 e 119,0 → 118,9 e 118,2.
Motor `profile.sh --pop 300 --ticks 720` (2 pares alternados): 5,43 e 5,57 → 5,44 e 5,42 µs/NPC-tick, 7502 KB iguais (a correção só roda quando o corpo de jogador chega à cama).
Gates: `verify.sh` 0 (unit 5261 ok), `client-test.sh` 856 passou, 0 falhou, `dotnet test tests/LivingWorld.Tests.Integration` 608 ok.

## Rodada 12 (#275, AD-247): o que foi feito
**[feito, teste + ao vivo]** P1.3 faltas (o uso encadeado atravessava a janela de saída), P1.4/5 casal sozinho (passo subdividido + parceiro pelo caminho do corpo livre + noite sem acordar por diversão): 30 dias de salto de admin com e sem corpo, os dois vivos (saúde 100 ao vivo), empregados, 0 faltas (`Playtest13Tests`; API na porta 5931, `scratchpad/play/rodada-12/live-*.txt`).
**[feito, teste]** humor com causa na psique (`psycheReason`), cama premium com a noite igual e o ganho em humor (`good-bed`), contas em dado (IPTU 60, água 10/h).
**[não feito]** câmera rente à cabeça e atrás da parede na soleira; visitante e dono sobrepostos; prompt "E Sofá" na banheira e "Fila" repetida; "Mandar embora" depois que a visita assenta (precisa de `Visits.Dismiss` no motor).
