# 9º teste de jogo de UX do sandbox do casal (#246, rodada 11, 2026-11-29)

Jogado no build de `9a6774f6` (rodada 10, #272) + as correções deste passo: API própria (porta 5977), cliente Godot 1600x900, **Sandbox: casal**, por passos (`--steps`, `resume` entre as sessões),
3 mundos novos (os dois primeiros expuseram os defeitos; o último, com tudo corrigido). Dia 1 (07:00 a 22:00) em dois mundos, dia 2 inteiro, dias 3 e 4 só em aceleração de admin.
Capturas em `/private/tmp/claude-501/-Users-aoliveira-Desktop-Projects-LivingWorld/7392251a-1ec6-4bf2-8382-62ad34632fdc/scratchpad/play/playtest-9/` (`d1-*`, `d2-*`, `e2-*`, `e9-*`, `h3-*`).
**[feito]** = corrigido aqui, com teste que falha sem a correção.

## O que foi jogado
- **Dia 1**: Jornal, candidatura, contratada (Monitor escolar, 8/h) e Rafael já empregado; "Os dois estão fora" com o botão "Pular para a volta do turno"; 14:01 Marina volta; contas do dia 4 no cartão.
- **Visitas** (o item da rodada): Seu Tomás tocou às 16:20 do **dia 1** (antes: nenhuma no dia 1), Receber, "Bater papo", sai depois de ~40 min; Dona Lúcia e Helena tocaram com o tempo a 300× e desistiram
  ("esperou na porta e foi embora", certo: a espera é de 3 min de mundo); Dona Lúcia mandada embora no dia 2 19:21; recusa social ("Marina não quis conversar") com motivo.
- **Ir visitar**: Marina tocou a campainha da Dona Lúcia (passo novo `gobuilding:8`, a rota do chão do motor): "abriu a porta e recebeu Marina", conversa, entra. A câmera de dentro **não seguia** [feito].
- **Casa**: ampliar pelo banheiro (`extend`): o sul é rua ("a rua está aí"), só o oeste serve; a banheira (45 + entrega 3) foi comprada sem ter onde pôr e o dinheiro acabou antes da ampliação [feito: aviso].
- **Rotina**: despertador 06:00 + "Hora do trabalho em 1 h" (o tempo cai a 1× nos dois), banho, vaso, comer, dormir 22:30, turno 08:00, G entre Marina e Rafael, Continuar (`resume`) 12 vezes.
- **Velocidades**: 1×, 10×, 60× e 300× medidas pelo relógio (2,2 h de mundo em 26 s a 300×); a campainha e o alarme descem a 1× e o jogador reaperta.

## P0 — impedia jogar como no The Sims
Nenhum novo. O P0 da rodada 8 (o que se compra não se usa) segue fechado: Navegar, Estudar e a banheira funcionam.

## P1 — estraga a experiência
1. **Recebida em casa alheia, a câmera ficava na rua** [feito]: o motor põe o corpo no prédio antes de ele cruzar a porta; o cliente só sabia por resposta a comando seu e a rede de segurança
   ("o corpo está fora da casa") desfazia o foco com a soleira. Agora relê a pose até 40 s após tocar e a soleira conta como planta (prova ao vivo: `dentro_da_casa=true`, ocupante 6).
2. **Sem visitas no 1º dia** [feito]: `needBelow` 80 com a companhia caindo 1/h de 100: o casal passava o dia 1 sozinho. Dado: `needBelow` 90, janela 10h–21h (sondas de 3 dias em 3 sementes: 14, 10 e 9 visitas no mundo, antes 7, 4 e 4; ao menos 1 no dia 1 em todas).
3. **Visitante sem resposta voltava cedo** [feito]: ficar sem resposta não gravava o último contato; o mesmo vizinho tocava de novo a menos do cooldown de 20 h (19,3 h na sonda).
4. **Comprar o que não cabe** [feito]: o dinheiro ia calado e a casa só dizia "não há onde pôr" ao pôr, sem sobra para ampliar. A compra agora volta com o aviso do motor ("amplie a casa").
5. **Corpo livre sob aceleração de admin (1 h/tick) deixa tudo chegar a 0** (aberto): ao vivo, 4 saltos de 2 s (dia 3 a 4) deixaram sono 0, higiene 0, diversão 0, saúde 20 com o livre-arbítrio
   ligado ("interrompeu Assistir TV para cuidar de si: Dormir" e o sono não subiu). Num teste de unidade com 72 ticks de 1 h o corpo se cuida (sono 28 a 96): depende de um uso longo em curso.
6. **Casa escura à noite**: às 19:21 ("Noite") a sala está quase preta e o visitante some no escuro (o "visitante quase invisível"): as luzes ligam só pelo interruptor do jogador. Falta luz automática
   quando há gente acordada e é noite (motor: `lit` já existe no retrato; falta o NPC acender). Não reproduzi o sumiço de dia: o visitante aparece bem (`e2-03`).

## P2 — polimento
1. **Sem balão no visitante** [feito]: só a casa do corpo recebia; agora também quem está a até 10 m do corpo (no máx. 2), pela ficha do motor. **Habilidade "Morador"** [feito]: vinha do nome do ofício;
   agora do período (`Dynamics.SkillBiases`, "Vida em casa"). **Textos com gênero** [feito]: "foi mandado embora" e "é bem-vindo" para a Dona Lúcia e a Marina; agora neutros, em dado.
2. Balão de quem está dentro de outra casa desenhado atrás do cartão do HUD; dica "Você está exausto" com sono 43; "Tenso" de novo sem causa na ficha da Marina (higiene 56); o 300× de `until`
   pode furar a campainha (era do passo de captura, que reaperta o 300×: `keepspeed`).
3. Cama premium recupera mais por hora e a noite acaba antes (Sims também), não conferi ao vivo; ampliar o banheiro só dá para o oeste e o jogador só descobre por tentativa.

## Notas (8º teste → 9º)
- **UX 7,7 → 7,9.** Subiu: visita no dia 1 com campainha e receber/mandar embora legíveis; entrar na casa do vizinho com a câmera certa; balão no visitante. Segurou: casa escura, humor sem causa.
- **Jogabilidade 7,2 → 7,5.** Há o que fazer na primeira tarde (receber, visitar, recusar); mas a aceleração de admin ainda deixa o corpo livre morrer e o dinheiro de 50 não sustenta ampliar + banheira.
- **Realismo 7,6 → 7,8.** Vizinhos com vida própria, cooldown real, anexo da casa pelo motor; faltam luz automática e o corpo livre no salto de tempo.

## Já é "nível The Sims aceitável"? **Ainda não.**
Perto no que se vê (cena, balões, avisos, visitas), longe em duas coisas que um Sims não deixa passar: **a casa à noite é um breu** (nenhuma luz acende sozinha) e **o salto de tempo mata o corpo livre**.
Faltam: (1) luz automática à noite com gente acordada; (2) o corpo livre se cuida a 1 h/tick (ou o salto de admin não vale com corpo conduzido); (3) o dia 1 sem dinheiro para a primeira compra (50) — ou renda.

## Próximas prioridades
1. Luz automática (motor + dado). 2. Corpo livre sob 1 h/tick. 3. Ampliar: o cliente mostra para que lado dá (o motor já diz "a rua está aí"). 4. Humor com causa. 5. Cama premium: noite igual, sono melhor.

## Medidas (sem regressão)
Cliente `stress:500` (3 por rodada, 2 rodadas alternadas contra `9a6774f6`): antes 116,2 / 116,0 / 116,6 e 116,5 / 116,1 / 116,3; depois 116,7 / 116,3 / 116,5 e 117,1 / 116,5 / 116,1 FPS. Casa aberta `fps:6`: 119,0 e
117,2 → 118,5 e 117,5. Motor `profile.sh --pop 300 --ticks 720` (2 pares alternados): 5,43 e 5,87 → 5,76 e 5,88 µs/NPC-tick (o ruído entre rodadas do mesmo código é 5,43 a 5,87), 7500 KB iguais. O mundo grande não tem visitas.
