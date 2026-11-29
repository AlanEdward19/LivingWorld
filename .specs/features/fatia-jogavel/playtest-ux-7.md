# 7º teste de jogo de UX do sandbox do casal (#246, #270, 2026-11-28)

Jogado no build de `9451a8b7` (7ª rodada) + as correções deste passo (API própria na porta 5987, cliente Godot 1600x900, **Sandbox: casal**), por passos (`--steps`, `resume` entre as sessões), em **vários mundos**: os primeiros expuseram os defeitos
(capturas em `run1/`, `run2/`); o último, já com tudo corrigido, foi jogado **do dia 1 07:00 ao dia 3 09:09** no mesmo mundo. Capturas em
`/private/tmp/claude-501/-Users-aoliveira-Desktop-Projects-LivingWorld/7392251a-1ec6-4bf2-8382-62ad34632fdc/scratchpad/play/playtest-ux-7/` (`a01`…`g01`; `run1/`, `run2/` = antes das correções).
**[feito]** = corrigido aqui, com teste que falha sem a correção (os dois de dado foram conferidos desligando o dado).

## O que foi jogado
- **Dia 1**: banho, fogão, mesa; jornal (30 min) → vagas na roda → candidatar-se; **entrevista recusada duas vezes** ("Não foi dessa vez: … sua chance era de 82%/55%", na tela e no livro); contratada no Escritório às ~10:00 (turno 09:00 já passado: "Faltou ao trabalho (1 de 3)" no aviso e tempo a 1×);
  loja: **pufe e quadro** comprados (50 → 23 com a entrega), "Seu pedido chegou: Pufe (… depósito da casa; tecla B)", modo comprar → `buyfind` "o motor diz que cabe" → "Pufe posicionado", "Quadro posicionado" (peças 14 → 16).
- **Noite 1 a 300×** (`bothlog`): Marina foi à cama às ~22:30 (sono 37 → 95) e acordou ~05:40; Rafael deitou ~22:45 e dormiu até ~06:20; o relógio **não caiu de 300×** em nenhum aviso crítico com o livre-arbítrio ligado (fome 45, bexiga 40, higiene 50, sede 40 atendidas por "Marina cuidou de si").
- **Dia 2**: às 07:00 "Hora do trabalho em 1 h" (tempo a 1×, pelo dado), às 08:00 **"Marina saiu para o trabalho (Auxiliar administrativo). Volta 17:01"** sem o jogador mandar [feito]; "Os dois estão fora — Marina volta às 17:01"; +72 de salário, "Voltou do trabalho. Desempenho do dia: 68%";
  contas do mês (Água 27, IPTU 90, Luz 9) e **"Pagar Água: 27" pela roda** (95 → 68); Rafael no turno com fome 93 → 75 e bexiga 54 → 38 (nada afundou).
- **Noite 2 → dia 3**: Marina deitou tarde (~00:30, depois de TV, vaso, banho, comida) e foi acordada às 08:00 pelo turno; Rafael dormiu ~23:30–06:00. Dia 3 09:09: os dois no trabalho; **desejos cumpridos** ("Assistir TV", "Tomar banho", "Cozinhar uma refeição"), "Marco alcançado: Casa arrumada / Mente curiosa", aspiração Conforto 30 pts.

## Provado ao vivo (o que a rodada 7 prometia)
| Item | Resultado |
|---|---|
| Os dois dormem a noite toda | **NÃO antes** (a 35/h a cama durava ~2 h e a ceia/luz/rotina cortavam o sono: Rafael ~3 h). **Depois [feito]**: Marina 22:30–05:40 (7 h), Rafael 22:45–06:20 (7 h); acordam descansados (sono ~95+) ou na hora do turno |
| 300× não cai com o livre-arbítrio | Provado: tarde e noite inteiras a 300× com 4 necessidades críticas atendidas; só caem `shift-soon`, `returned`, `absent` (dado) |
| Corpo livre procura antes do crítico | Provado: come com a fome a ~46, vaso a ~33–40, banho a ~50 ("cuidou de si"), antes do crítico (14–18) |
| Turno do Rafael com fome/bexiga | Provado: fome 93 → 75 e bexiga 54 → 38 em 8 h (as pausas do dado caem na hora) |
| Entrevista recusada / falta ao turno | "Não foi dessa vez" 2× na tela; "Faltou ao trabalho (1 de 3)" no aviso e no livro |
| "Indo:" some ao chegar; faixa de pausa | "Indo: Moradia…" sumiu na chegada (`b03`); "Tempo pausado (menu aberto)" não cobre a roda nem outra faixa (`c01` do run 2) |
| Peça nova comprada e posta; conta pela roda; desejo | Provados (acima) |

## P0 — impedia jogar como no The Sims
1. **A noite durava ~2 h** [feito]: `SleepRecoverPerHour` 35 + a cama (bônus 3) dividindo a duração: 8 h / 4. Agora 9/h (queda 4/h acordado: 16 h = 64 pontos = ~7 h), a cama não encurta (`ObjectUse.DurationHours/Ms`), a ação acaba **descansada** (`ObjectUse.Rested`, só para quem se deitou cansado) e `Sleep` pode durar 10 h.
2. **O sono era cortado por três coisas** [feito]: a ceia antes de deitar (`SupperBeforeSleep` com a noite de 10 h comia sem apetite em laço, 2,4 h acordado), a luz que o parceiro levantava para apagar e a rotina que recomeçava o sono de quem já descansou.
3. **O corpo livre não ia ao trabalho** [feito]: com o livre-arbítrio ligado o jogador que não conduz perdia o emprego em 3 dias (só o parceiro saía sozinho). Dado `careers.rules.freeWillGoes`: sai na hora, como o carro do Sims; ordem de andar/usar vence.

## P1 — estraga a experiência
1. **Dormir 9 h com a bexiga a 0** [feito]: a ordem de Sono (cama ou livre-arbítrio) bloqueava o livre-arbítrio; dado `NeedCritical.wakeForCritical`: quem dorme acorda para a necessidade crítica (não o sono) e volta à cama pela hora de deitar.
2. **Posse presa** (aberto): fechar o cliente sem `unplayer` (queda, kill) deixa o corpo preso ("Este NPC já é controlado por outro jogador") mesmo reiniciando a API; só um mundo novo solta. Precisa de soltar posse de sessão morta.
3. **Turno sem diversão**: a diversão cai de ~30 a 0 nas 8 h fora (os efeitos de turno só cuidam de fome e bexiga) e a volta é "Péssimo/Tenso" (nota 17). (aberto)
4. **Deita com a bexiga a 47** (acorda a 9): falta "passar no vaso antes de deitar" no caminho da hora de deitar do corpo livre (o parceiro já passa). (aberto)

## P2 — polimento
1. "Recursos foram perdidos" ×24–29 no histórico (evento sem lugar, `ResourceLost`; não vai à tela, mas infla a lista de acontecimentos); "Contratado" e "Não foi dessa vez" aparecem duplicados no histórico (aviso + aviso segurado).
2. Barra "Procurar emprego 74%" ficou na tela com o mundo pausado pela roda das vagas; "Água paga: -25." com sinal; "Dormir · 480 min" no rótulo quando o sono a 0 leva ~11 h.
3. "O corpo está fora da casa: o foco da casa foi desfeito" ao retomar um mundo; `until` do passo de captura roda em tempo real (900 s) quando o tempo cai a 1×.

## Notas (6º teste → 7º)
- **UX 7,3 → 7,6.** Subiu: avisos do desfecho ("Não foi dessa vez", "Faltou ao trabalho"), "Indo:" que some, pausa sem sobreposição, "Seu pedido chegou", mais peças, contas pela roda, desejos que fecham. Segurou: erros de sessão sem saída (posse presa), diversão no turno.
- **Jogabilidade 6,5 → 7,1.** O laço "acorda, cuida de si, vai ao trabalho, volta, paga, dorme 7 h" corre sozinho por 3 dias a 300× e o jogador só decide o que quiser; antes ele perdia o emprego e o corpo ficava 2 h na cama.
- **Realismo 7,0 → 7,5.** Noite de 7 h com recuperação gradual, acorda para o vaso, procura antes do crítico, turno com fome e bexiga em dia. Falta: passar no vaso antes de deitar, diversão do turno, despertador.

## Já é "nível The Sims aceitável"? **Ainda não, mas perto**
- **UX nível Sims: quase** (cena, dia, avisos e roda fecham; a cena não dá saída para sessão presa nem mostra a rotina da casa em balões).
- **Interações realistas: quase** (noite e turno realistas; faltam as pequenas rotinas: vaso antes de deitar, despertador, diversão no trabalho).
- **Jogabilidade aceitável: sim, no laço do sandbox de 3 dias** (pela primeira vez sem o jogador precisar apagar incêndios); falta variedade para sustentar 10 dias.
O que mais pesou: o "dormiu a noite toda" estava errado em três lugares ao mesmo tempo (taxa, duração da cama e ceia/luz), e só o jogo ao vivo com o relógio a 300× mostrou a soma; os testes de unidade passavam em cada parte.

## Próximas 5 prioridades
1. **Sessão que sobrevive**: soltar posse de sessão morta (tempo sem sinal, "assumir de volta") e `until` em horas de mundo. (motor + cliente)
2. **Rotina da noite**: passar no vaso/banho antes de deitar (`bedtime.before` em dado) e despertador no horário do turno. (dado + motor)
3. **Turno com vida inteira**: diversão e social durante o turno (`awayEffects` em dado) e `ResourceLost` sem lugar fora da lista. (dado + motor)
4. **Mais casa para jogar**: mais móveis com uso (estante, cama de solteiro, bicicleta), conta atrasada com consequência visível e visitas dos vizinhos. (dado + motor)
5. **Balões e humor**: pensamento/humor visível sobre o corpo (o motor já diz a emoção e o desejo) para a rotina da casa se ler sem abrir o cartão. (cliente)

## Corrigido neste passo (AD-241)
Sono 9/h e noite descansada (`Rested`, cama não encurta), ceia/luz/rotina que não acordam quem dorme, `NeedCritical.seek`, `wakeForCritical`, `careers.rules.freeWillGoes`. Testes: `Playtest7Tests` (+5: noite de 6 h+, procura antes do crítico ×3, vai ao turno sozinho, acorda para a bexiga), `Playtest6Tests`/`Sandbox258Tests`/`Careers263Tests` ajustados (≥ 6 h dormindo).
