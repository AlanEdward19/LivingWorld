# 11º teste de jogo de UX do sandbox do casal (#246/#275, depois da rodada 12, 2026-11-29)

Jogado no build de `02dd21cc` + as correções daqui: API própria (porta 5941), cliente Godot 1600x900, **Sandbox: casal**, por passos (`--steps`, `resume`), um só mundo por ~50 dias de mundo.
Capturas em `/private/tmp/claude-501/-Users-aoliveira-Desktop-Projects-LivingWorld/7392251a-1ec6-4bf2-8382-62ad34632fdc/scratchpad/play/playtest-11/` (`a1`, `b*`, `c1`, `d*`, `e1`).
**[ao vivo]** = visto no jogo; **[teste]** = só em teste de unidade; **[feito]** = corrigido aqui, com teste.

## O que foi jogado
- **Dia 1** [ao vivo]: 120 de dinheiro, Jornal, candidatura (Monitor escolar, entrevista às 08:00), turno (+47), luzes acesas pelo motor às 19:20, Seu Joaquim tocou a campainha (esperou e foi embora: o roteiro não atendeu), dormiu.
- **Dia 2** [ao vivo]: despertador, café, turno de Marina e de Rafael (que se empregou sozinho: Auxiliar administrativo), contas (Água 12, IPTU 60, Luz 15), cochilo de Marina às 14:00 com sono 26.
- **Salto de admin sem cliente** [ao vivo]: 12 saltos de 8 s (dia 2 ao 34): os dois com saúde 100, empregados, **promovidos** (Professor, Coordenador), 0 faltas, 0 contas abertas, dinheiro 1585 e 3808.
- **Salto com o corpo conduzido** [ao vivo]: dias 34 a 50 com Rafael conduzido.
- Velocidades 1×/10×/60×/300× (campainha e aviso desceram a 1×), Continuar ~10 vezes, G, **Esc** dentro de casa (com e sem pausa).
- **Não vi ao vivo**: visita recebida e "Mandar embora" depois de assentar (nenhum vizinho tocou no dia 2: cooldown de 20 h do dado), banheira (não comprada), câmera de soleira.

## P0 — impedia jogar
1. **Esc com o corpo conduzido tirava o foco da casa** (reportado pelo dono) [feito, ao vivo + teste]: `Shortcuts.escape` chamava `exit_building` com o jogador no corpo: o interior era desmontado e a figura parecia saltar para outro lugar. Agora o Esc abre/fecha a pausa e nada se move (ao vivo: corpo (6,03; 6,5) e Rafael (8; 9) iguais antes, na pausa e depois; `escape_pauses`).

## P1 — estraga a experiência
1. **Corpo conduzido sob salto de admin vira "boneco de barra"** [feito, ao vivo + teste]: Rafael conduzido chegou a companhia 2%, diversão 7%, higiene 14%, saúde 91 (dias 36 a 50): só o fundo do poço (10%) o movia. Novo dado `NeedCritical.leisure` (diversão e companhia a 30, só para o conduzido, fora de `seek` para não acordar a noite) e `NextCheckMs` o acorda no cruzamento. Teste: `Playtest14Tests` (2 sementes × 14 dias, a noite nunca abaixo de 20). Não revalidado ao vivo.
2. **Câmera rente à cabeça em passagem estreita e atrás da parede na soleira** [não feito]: o plano de 3ª pessoa (`plan_third`, `STREET_VIEW_M`) já sobe e deixa a parede translúcida; sem reprodução fiável não mexi às cegas (risco de regredir o enquadramento de casa). Segue na #275.

## P2 — polimento
1. **"Usar o vaso" repetido**: 7 avisos `need-auto` seguidos de Rafael conduzido sob salto (o uso começa e não assenta) [aberto].
2. Marina acordou com sono 58 no dia 2 (Rafael 99) depois de dormir da 01:00 às ~04:00: a hipótese é o 300× do roteiro durante o sono, não reproduzido [aberto].
3. O trabalho zera a diversão em um turno (volta a 0 às 14:00; a TV a recupera em seguida): rendimento de turno alto demais no dado [aberto].
4. A visita só vem uma vez por vizinho em 20 h: o dia 2 não teve nenhuma; sem Dona Lúcia/Helena puxando conversa a casa fica quieta [aberto].
5. O parceiro/conduzido come quando a barra cruza 45, não em horário de refeição (jantar à 00:30 no dia 1) [aberto].

## Sobras do #275 feitas
- **(a) Mandar embora depois da visita** [feito, teste]: `Visits.Dismiss` + oferta `visit`/`dismiss` (texto `send`, efeito `dismissed` em `social.json`, sem ele `turnedAway`); `Visits272Tests`. Não visto ao vivo.
- **(b) Visitante e dono sobrepostos/no chuveiro** [feito, teste]: `SideCell` põe quem chega numa célula livre, fora da pegada das peças, com passo válido; `Visits272Tests`.
- **(c) HUD** [feito, teste]: o uso em curso não volta como oferta (a "Fila" repetia o banho) e o aviso do E diz "Na fila · Sofá ▸" com o corpo ocupado; `Playtest14Tests`, `test_busy`.
- **(d) Câmera** [não feito]: ver P1.2.
- **Marina volta com bexiga e higiene baixas?** Crível: ao voltar às 14:00 ela estava com bexiga 39–60 e higiene 50–58, sobre as linhas `seek` (40/50); cuida-se em ~1 h. Não precisou ajuste de dado.

## "Uma pessoa real faria isso?"
- **Sim**: cochilar à tarde com sono 26; tomar banho ao chegar do trabalho; Rafael achar emprego sozinho e ser promovido; poupar o que sobra depois de contas.
- **Não (boneco movido por barra)**: comer só quando a fome cruza 45 (sem hora de refeição, jantar à meia-noite); ficar 5 h parada em casa até uma barra cruzar a linha; juntar R$ 3,8 mil sem comprar nada nem ter meta; o vizinho tocar uma vez e desistir sem tentar de novo no mesmo dia; o conduzido ignorar a solidão até 10% (corrigido em dado, a validar ao vivo); o turno de trabalho consumir a diversão inteira.
- Falta plano do dia (acordar, trabalhar, almoço, lazer), contexto social (a quem visitar e por quê), motivo de gastar dinheiro.

## Notas (10º teste → 11º)
- **UX 8,0 → 8,1.** A pausa já não desmonta a casa; aviso da fila mais claro; câmera de soleira segue o ponto fraco.
- **Jogabilidade 7,6 → 7,7.** Dia de emprego, contas e visita fecham; pouco a fazer à tarde (sem metas de gasto, sem vizinhos insistentes).
- **Realismo 7,8 → 7,6.** O casal sobrevive 50 dias e progride, mas a rotina é de barra (refeição sem hora, lazer só no limite, dinheiro parado).

## Já é "nível The Sims aceitável"? **Não.**
Uma tarde de The Sims mostra gente que decide o que fazer (comer na hora do jantar, ligar a TV, chamar o vizinho) e uma câmera que não atrapalha; aqui o casal sobrevive e trabalha, mas age quando a barra cruza uma linha e a câmera da soleira ainda cobre a cena.
Faltam: (1) rotina de refeições e plano do dia por dado; (2) câmera de passagem estreita e de soleira; (3) validar ao vivo o `leisure`, o "Mandar embora" e o recado do vaso repetido; (4) motivo de gastar (metas, compras).
Polimento que não bloqueia: texto "Na fila", visita só uma vez, dica de cooldown, diversão do turno.

## Medidas (sem regressão; contra `02dd21cc`, 2 rodadas alternadas)
Cliente `stress:500`: 115,4/116,3/116,7 e 116,2/116,2/116,7 → 116,0/116,7/116,3 e 116,1/116,2/115,8 FPS. Casa aberta `fps:5`: 119,7 e 119,0 → 120,0 e 119,4.
Motor `profile.sh --pop 300 --ticks 720`: 5,632 e 5,572 → 5,469 e 5,384 µs/NPC-tick, 78 B/NPC-tick iguais.
Gates: ver o fim do relatório da entrega (`verify.sh`, `client-test.sh`, integração).
