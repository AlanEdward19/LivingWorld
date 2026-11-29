# 6º teste de jogo de UX do sandbox do casal (#246, #269, 2026-11-28)

Jogado no build de `c8b4b212` (6ª rodada) + as correções deste passo (API própria na porta 5996, cliente Godot 1600x900, **Sandbox: casal**), por passos (`--steps`), em **5 mundos novos**: os 3 primeiros expuseram os defeitos (com as capturas em `pre/`, `pre2/`),
o último, já corrigido, foi jogado do **dia 1 ao dia 3 (08:20)** no mesmo mundo, com `resume` entre as rodadas do cliente. Capturas em
`/private/tmp/claude-501/-Users-aoliveira-Desktop-Projects-LivingWorld/7392251a-1ec6-4bf2-8382-62ad34632fdc/scratchpad/play/playtest-ux-6/` (nomes `k01`…`k09`, `l01`…`l05`; `h0x`/`g3` antes das correções).
**[feito]** = corrigido aqui, com teste que falhava antes. **Não provado ao vivo**: dormir do jogador à noite (só o livre-arbítrio), pagamento das contas.

## O que foi jogado
- **Dia 1**: vaso, banho, fogão, mesa (`k01`); compra do **sofá** na loja ("Comprou Sofá: na loja, em seu nome", 50 → 20; "Seu Tomás entrega por 3: chega hoje às 08:00", rota de 8 células, `k03`); clicar na própria porta de longe **entra** (`k04`, `prédio=4`); noite a 300× sem ordem.
- **Dia 2**: o sofá chegou ao depósito; modo comprar → "Na casa": `buyfind:#0,sala` → "o motor diz que cabe em x=1 y=2, giro 180, verde=true" e o clique **pôs** ("Sofá posicionado", peças 14 → 15, `k07`–`k09`): **P1-3 do 5º provado**.
- **Dia 3**: 05:06 "Noite", 06:06 "Amanhecer", 08:13 antes "Amanhecer" (3 h, agora 2 h); porta do Escritório com a câmera de rua à altura do corpo, rótulo "Escritório" legível e a roda ao lado (`l04`).
- Em mundos à parte: jornal → vagas na roda "Candidatar-se: … 1 min de ida · chance 55%" (a caminhada real foi ~20 s de mundo); contratada na porta do empregador, o aviso da entrevista **sumiu** depois ("Contratado …", só `search` e `hired` no livro); turno de 8 h com "Os dois estão fora" e "+70 salário, desempenho 73%".

## Provado ao vivo (o que a rodada 6 prometia)
| Item | Resultado |
|---|---|
| Sol e fase do dia | Dia 1/2/3: nascer 5,3 e pôr 18,7 iguais no cliente e no motor; nunca "Noite" de manhã; 19:43 do dia 2 "Noite" depois do pôr [feito: "Amanhecer" só 2 h] |
| Rafael come, usa o vaso, trabalha | Come (hunger 38 → 98 em 2 h), toma banho (hygiene 49 → 93), vaso (13! → 97), vai ao trabalho sozinho 08:50 ("Rafael está no trabalho") |
| Rafael dorme na cama à noite | **NÃO, antes da correção**: 2 noites seguidas Eat 21:07–23:14, depois Work até sono 8 (23:14–05:56). **Depois [feito]**: deitou ~00:00, acordou às 05:00 com sono 100 |
| Corpo livre age no crítico | **NÃO, antes da correção**: bexiga 0, higiene 0, saúde 100 → 79 em 8 h com U ligado. **Depois [feito]**: "Marina cuidou de si: Tomar banho / Usar o vaso / Assistir TV / Comer à mesa", e dormiu sozinha (sono 0 → 96) |
| Fome a cada ~5 h | A barra cai 6,5/h (90 → 53 em 5,6 h) e o parceiro come a ~38–48; o corpo livre só come no crítico (18), ~10 h depois |
| Sofá comprado → depósito → sala | Provado (acima) |
| Câmera de soleira, rótulos, clicar na porta | Provado: porta do Escritório sem cabeça cobrindo a tela; casa entra de qualquer lugar da cidade em 0,6 s |
| Ida do jornal; aviso da entrevista | Coerente ("1 min de ida"); aviso some no desfecho (contratada ou recusada: "Não foi dessa vez") |

## P0 — impede jogar como no The Sims
1. **Livre-arbítrio não existia na prática** [feito] (2 causas, 2 testes): `TryCritical` exigia a célula-âncora do domicílio, mas o corpo conduzido anda pela casa (a célula dele sai da âncora); e o uso da cama delega a ordem **Sono** ao corpo, que ficava com ela para sempre (nunca mais "sem ordem": nem higiene, nem bexiga). `PlayerGround.InsideBuilding`; a ordem volta a "à toa" quando o Sono acaba (`SkipEnding` aceita o fim nesse estado).
2. **O parceiro não deitava** [feito]: com o sono urgente (~22:30) o `Work` da utilidade (50 + 29 de personalidade = 79) vencia o sono (73): "trabalhava" de madrugada. Para quem tem necessidades do catálogo e a rotina não é Work, vira Sono.

## P1 — estraga a experiência
1. **Latência do livre-arbítrio**: uma necessidade crítica por despertar (de hora em hora) e o sono só no crítico (12): Marina ficou 24–31 h acordada, **faltou ao turno** ("Faltou ao trabalho (1 de 3)"), higiene 3, bexiga 13 antes de se cuidar. Falta a fila de críticas sem esperar 1 h e o sono noturno pela rotina.
2. **O tempo cai a 1× a cada aviso crítico** (4 a 5 vezes numa noite a 300×) mesmo com o livre-arbítrio ligado e cuidando: o jogador reaperta 300× sem parar. `stopKinds` (dado) deveria ignorar `need-critical` com o livre-arbítrio ligado.
3. **Turno do parceiro sem vida**: sozinho, Rafael fica 8 h no posto (8,11) com a fome 88 → 39 e a bexiga em 13! e só "ganha" almoço e vaso na volta (o salto do turno); sem pausa real nem consequência.
4. **A barra de sono cai dormindo** (36 → 8) e só sobe de uma vez ao acordar (vale também para quem dorme na cama pelo jogador).

## P2 — polimento
1. Fixados: dica "entediado → Fogão" é a **TV** [feito, `HomeLife.Hint` pelo uso que mais atende]; "Amanhecer" 3 h → 2 h [feito, `test_weather`].
2. Ler o jornal abre a roda com as vagas e **pausa o mundo** (faixa "Tempo pausado (menu aberto)", certa, mas surpreende: quem esquece a roda aberta vê o relógio parado); a faixa sobrepõe a dica de cima.
3. O aviso "Indo: Moradia…" fica na tela depois de chegar (entrou em 0,6 s); "Chão firme −5% (lama ou neve)" no verão do dia 1.
4. Entrevista recusada não tem aviso na tela (só no livro de avisos): "Não foi dessa vez" deveria subir como o "Contratado".

## Notas (5º teste → 6º)
- **UX 7,0 → 7,3.** Subiu: sol e fase certos nos 3 dias, rótulo e câmera na porta, clicar na casa entra, dica de necessidade pela cama ("Sua cama: a 11 células, à frente e à esquerda"), o corpo se cuida e avisa ("Marina cuidou de si"). Segurou: o jornal que pausa, o tempo que cai a 1×.
- **Jogabilidade 6,0 → 6,5.** O laço completo (rotina → vagas → turno → compra → entrega → sala) fecha em 3 dias sem trava de tela e agora há pressão de verdade (necessidades que pedem e o corpo que atende); falta o ritmo: o corpo livre dorme tarde demais e perde o turno.
- **Realismo 6,5 → 7,0.** Rafael dorme, come, toma banho e vai ao trabalho; a fome e a bexiga seguem o relógio. Falta o turno dele ter vida e o sono recuperar gradualmente.

## Já é "nível The Sims aceitável"? **Ainda não**
- **UX nível Sims: quase** (a ilusão da cena e do dia fecha; falta fluxo sem pausa surpresa, avisos coerentes e a roda/banners limpos).
- **Interações realistas: quase** (o casal vive a casa sozinho; o turno e o sono gradual ainda quebram a ilusão).
- **Jogabilidade aceitável: ainda não**: até este passo o "livre-arbítrio ligado" era letra morta e o 6º passo o declarou provado só em teste de unidade; agora age, mas devagar (uma necessidade por hora, sono só no crítico), e o jogador que não conduz perde o emprego em 3 dias.
O que mais pesou: duas rodadas diziam "provado" sem o jogo ao vivo mostrar, e as duas causas estavam na fronteira motor↔corpo conduzido (célula do domicílio, ordem que não expira), exatamente onde os testes de unidade não andam.

## Próximas 5 prioridades
1. **Autonomia no ritmo certo**: fila de críticas em um só despertar, sono pela rotina (hora de deitar) e não só no crítico, `need-critical` sem derrubar o tempo com o livre-arbítrio ligado. (dado + motor)
2. **Turno vivo**: almoço e vaso do parceiro durante o turno (não no salto), consequência e aviso quando o corpo livre perde o turno. (dado + motor)
3. **Sono que recupera dormindo**: efeito gradual do descanso e da refeição durante a ação, barra que sobe. (motor + cliente)
4. **Fluxo do jornal e avisos**: vagas sem pausar o mundo (ou pausa explícita), "Não foi dessa vez" na tela, toast de viagem que some ao chegar, banner de pausa sem sobrepor. (cliente)
5. **Mais casa para jogar**: pagar a conta na roda, comprar além do sofá com o saldo, desejos e aspiração fechando em sessões de 3 dias. (motor + cliente)

## Corrigido neste passo (AD-239)
Parceiro dorme (Work não vence o sono urgente), livre-arbítrio age de qualquer célula da casa e depois de dormir, dica de diversão é a TV, "Amanhecer" 2 h. Testes: `Playtest6Tests` (+5 casos; o do sono urgente, o da outra célula e o do depois de dormir falhavam antes), `HomeLifeTests` (+1), `test_weather.gd` (+1).
