# 8º teste de jogo de UX do sandbox do casal (#246, #271, #272, 2026-11-29)

Jogado no build de `b4492a1d` (rodada 8) + as correções deste passo (API própria na porta 5988, cliente Godot 1600x900, **Sandbox: casal**), por passos (`--steps`, `resume` entre as sessões).
Os primeiros mundos (`run1`) expuseram os defeitos; o último, já com o build final e **sem reiniciar a API**, foi jogado **do dia 1 07:00 ao dia 6 10:40**, alternando Marina e Rafael (tecla G).
Capturas em `/private/tmp/claude-501/-Users-aoliveira-Desktop-Projects-LivingWorld/7392251a-1ec6-4bf2-8382-62ad34632fdc/scratchpad/play/playtest-ux-8/` (`a*`, `f*`, `h-*`, `j-fim`).
**[feito]** = corrigido aqui, com teste que falha sem a correção (conferido tirando a correção).

## O que foi jogado
- **Dia 1**: Jornal, vagas na roda, candidatura (recusada com 82%: "Não foi dessa vez", na tela e no diário), de novo, contratada; Marina na rua com a bexiga caindo **voltou sozinha para casa** (aviso "voltou para casa") e usou o vaso [feito];
  Rafael comprou computador e estante (`buy`, `deliver` com hora, `fetch` nas mãos, `drop`, modo comprar `buyfind`/`buyclick`), usou Navegar, Estudar e Ler; noite: vaso e banho antes de deitar, os dois dormem ~22:10.
- **Dia 2**: Marina acorda, toma banho e sai para o turno sozinha; conta de Água 27, IPTU 90, Luz 8 (vence dia 4); volta às 17:01 com a diversão em 67 (era 0 na 7ª rodada).
- **Dias 3 a 6** a 300×: despertador e "Hora do trabalho em 1 h" todo dia, promoção (Analista, 14/h), multa de conta atrasada (2, 9, 1) e o cartão com "⚠ Água 29 · vence dia 4", banheira comprada (45 + entrega 3).

## Provado ao vivo (o que a rodada 8 prometia)
| Item | Resultado |
|---|---|
| Fechar o cliente à força e voltar ao mesmo corpo | **Sim**: `kill -9` e reabrir em 15 s volta ao mesmo corpo sem 409; passados 45 s o hospedeiro solta o corpo (`playersPresent` 0, tempo volta a 1×) e o jogador o pega de novo. O "Continuar" não devolve o corpo sozinho: é preciso escolher a pessoa |
| Rotina da noite | Sim: "Rafael cuidou de si antes de deitar: Tomar banho", "Marina cuidou de si antes de deitar: Usar o vaso", "foi dormir"; higiene 51 → 97 e bexiga 43 → 96 antes das 22:00 |
| Despertador antes do turno (caso forçado) | Sim: Marina acordada até 03:00 (livre-arbítrio desligado), deita com sono 20; 06:00 "O despertador tocou: Monitor escolar, às 08:00", "Hora do trabalho em 1 h"; acorda cansada (sono 45) |
| O corpo volta do turno sem diversão em 0 | Sim: 72 → 67 em 7 h (Marina), 90 (Rafael) |
| **Comprar e usar estante, computador, banheira** | **NÃO antes** (P0): o computador posto não aparecia na roda. **Depois [feito]**: Navegar fun 72 → 93, Estudar sobe a Administração, Ler sobe a Didática (nova linha no cartão). Banheira: o motor diz "não há onde pôr: tire um móvel do caminho ou amplie a casa" (o banheiro não tem lugar sem vender a pia) |
| Histórico sem spam | O diário não repete ("Recursos foram perdidos" ×N só na lista Acontecimentos: 300 linhas em 3,6 h, aberto, P2). **Antes** dizia "Agiu"; **depois [feito]** "Usou: Estudar no computador", "Candidatou-se a uma vaga", "★ Contratado", "+72 salário" |
| Conta atrasada com consequência | Multa e aviso no cartão (⚠); o corte de luz/água não chegou até o dia 6 10:40 (a conferir) |
| Balões de ação e humor | Sim: "Dormindo", "Assistir TV", "Ler um livro", "Navegar na internet", "Conversando", "Trabalhando" e o humor, legíveis e sem cobrir a ficha; mas o humor "Tenso" ficou dias sobre os dois sem causa na ficha |
| Barra "Procurar emprego 74%" | Com o mundo pausado a barra congela no que o motor diz (34%, "faltam 20 min": certo). O que sobrava era a contagem local passar do fim enquanto a roda das vagas pausa: **[feito]** o aviso do jornal (fim do uso) solta a barra. Não reproduzi o 74% ao vivo; o conserto é por leitura do código e teste |
| FPS com a casa aberta e balões | `fps:5` 120,0 (monitor 120 Hz; 3016 nós, 1821 objetos) com computador, estante e balões; `stress:500` 115,8/116,2/116,4 → 116,5/116,4/116,5 (2 rodadas alternadas) |

## P0 — impedia jogar como no The Sims
1. **O que se compra não se usava** [feito]: `ObjectOffers` só percorria `FurnishingFor(tipo)`; as peças compradas entram depois na planta e nunca eram oferecidas. A AD-242 só testava `ObjectUsage.Begin`. Agora percorre a planta (`HomeFurniture.Of`); teste pela oferta.
2. **O parceiro preso por horas** [feito]: o alvo de uma interação social ficava com a tarefa quando quem começou a largava: a Marina 5 h "Comendo" com bexiga 0, o Rafael "Conversando". Prazo próprio do alvo (`until + 1 ms`) o solta e acorda.

## P1 — estraga a experiência
1. **Corpo livre na rua com a bexiga a 15** [feito]: depois da vaga ficou 5 h fora; agora volta para casa (`CriticalNeeds.GoHome`). **Turno perdido** [feito]: comia às 07:00 e o laço só olhava a hora cheia; agora há janela `[sair, começo]`.
2. **Aviso de uma pessoa lido como da casa** [feito]: `Npc == 0` era a Marina (NPC 0): o Rafael via a contratação e a recusa dela e o diário repetia o salário. Corrigido na carreira e no diário; o diário também não zera ao reconectar.
3. **Cozinhar 2 a 3 h sem parar com a bexiga caindo a 0** (aberto, parceiro): `Eat` longo não cede à necessidade crítica; numa sonda o corpo ficou em `Travel` com a bexiga a 0. Rafael ficou com sono 14 a 17 depois de ser solto no meio da noite (`unplayer` dormindo).
4. **A 300× o tempo cai a 1× ~6 vezes por dia** (alarme, hora do trabalho, volta, contas) e o jogador reaperta; sem cair, o laço do dia seria fluido (aberto).

## P2 — polimento
1. Habilidades com o mesmo nome "Ofício" (Administração e Didática no cartão); humor "Tenso" sem causa; "−1 comida/água/sono" sobrepostos sobre o corpo; Rafael "Assistir TV" em pé dentro da cama.
2. Lista Acontecimentos sem agrupar (×N) como o diário; dinheiro sobrando (378) sem o que comprar nem pagar sozinho; banheira sem dica de vender a pia.
3. Passo `until` do dev trunca "07:30" para a hora cheia.

## Notas (7º teste → 8º)
- **UX 7,6 → 7,7.** Subiram: balões e humor, diário que conta o dia, barra, sessão que volta. Seguraram: humor sem causa, tempo que cai a 1×, "Continuar" que não devolve o corpo.
- **Jogabilidade 7,1 → 7,2.** O dia corre sozinho por 5 dias (acorda, cuida, trabalha, paga salário, dorme) e a casa tem o que fazer; mas o item de destaque da rodada (comprar e usar) não funcionava, e o parceiro ficou preso.
- **Realismo 7,5 → 7,6.** Rotina da noite, despertador, turno e voltar para casa fecham; faltam interromper o que é longo pela necessidade e a noite do parceiro solto.

## Já é "nível The Sims aceitável"? **Ainda não, mas perto**
- **UX nível Sims: quase.** A cena fala (balões, diário, avisos); falta o humor ter causa visível, o "Continuar" devolver o corpo e o tempo não cair a 1× todo dia.
- **Interações realistas: quase.** Pequenas rotinas fecham (vaso, banho, despertador, turno); o parceiro ainda cozinha 3 h com a bexiga a 0.
- **Jogabilidade aceitável: sim para 3 dias, não ainda para 10**: sem visitas e sem o que gastar o dinheiro, e a banheira exige vender a pia sem dizer.
O que mais pesou: dois defeitos que os testes de unidade deixaram passar (a peça comprada fora da roda; o alvo social órfão) só apareceram jogando 5 dias seguidos.

## Próximas 5 prioridades
1. **Necessidade interrompe o que é longo**: cozinhar, viajar e socializar cedem à crítica; solto no meio da noite continua dormindo. (motor)
2. **"Continuar" devolve o corpo** e o tempo não cai a 1× por aviso já lido (as paradas viram faixa). (cliente + hospedeiro)
3. **Visitas de vizinhos** (#272, aberta) e o que fazer com o dinheiro (conta paga sozinha opcional, mais móveis). (dado + motor)
4. **Humor com causa e nomes de habilidade em dado**; banheiro: dica de vender a pia. (dado + cliente)
5. **Acontecimentos agrupados (×N)** e o corte de conta visto ao vivo. (cliente + motor)

## Corrigido neste passo (AD-243)
Oferta das peças compradas, alvo social órfão, volta para casa do corpo livre, janela de saída para o turno, aviso por pessoa, diário que lê a carreira e diz o uso, barra da busca. Testes: `Round8Tests` (+6), `test_playtest_ux8`. Motor `profile.sh --pop 300 --ticks 720`: 5,65 / 5,73 → 5,58 / 5,41 µs/NPC-tick (ruído), 78 B/NPC-tick iguais.
