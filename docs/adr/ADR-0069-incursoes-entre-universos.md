# ADR-0069: incursões, universos que colidem

- **Status**: proposto
- **Data**: 2026-12-23
- **Decisores**: Alan (dono do projeto), pelas issues [#687](https://github.com/AlanEdward19/LivingWorld/issues/687) e [#691](https://github.com/AlanEdward19/LivingWorld/issues/691)

## Contexto
O dono pediu universos colidindo um com o outro, com um causador multiversal e formas de disparar, sem nada fixo no
código. A ADR-0008 diz que **não há fusão de linhas**, e a ADR-0068 que só um universo roda por vez e que um mundo não
enxerga os outros. A colisão precisa caber nas duas.

## Decisão
**A incursão é um evento anexado aos dois registros, nunca uma fusão de estados.** O livro dela (`IncursionBook`) mora no
registro do multiverso; começo, etapas, ato e fim entram no diário por `Append`, com a data de cada lado e a causa. Dois
snapshots nunca são somados: o desfecho "fusão" é a **travessia de todo o povo** do universo menos estável para o outro,
pela mesma cápsula de um viajante, e o universo de onde saíram se fecha.

**O que cada mundo sabe.** O hospedeiro põe em cada lado uma cópia do que se vê dali (`WorldIncursion`: causa, nome do
outro, lugar, etapas). Daí em diante o mundo vive as etapas pela própria data, com os próprios sorteios. O que ele faz com
a fronteira (desgastar, rasgar, remendar, estudar, perder a causa) sai como **ato pendente** (`IncursionDeed`), que o
hospedeiro leva ao registro na virada do dia. O universo parado vive o mesmo quando paga a dívida; antes do desfecho ela
é paga até o prazo, um universo de cada vez. Nunca há dois mundos no mesmo tick. O que o parado fez ao viver a dívida conta a partir
de agora, não no passado do outro: remédio que chega depois do prazo vira cicatriz, não colisão evitada.

**Causa por dado.** `Multiverse.Incursions.Causes` é uma lista; o motor só conhece os tipos: `Wear` (atos do diário e
viajante que convive com quem ele é ali), `Anchor` (a morte de quem ligava dois universos), `Being` (quem tem o poder
`multiverse.tear:<%>`), `Artifact`, `Machine` e `Order` (o admin). Toda incursão aponta para uma causa declarada, e a causa
guarda objetivo, meios, fraqueza e pistas.

**Força.** `força = causa (enquanto existe) + desgaste dos dois − remendos − estudo`. Abaixo de `CloseBelow` os universos
se soltam: antes da última etapa, sem dano; nela, com cicatriz. No prazo vale o primeiro desfecho declarado cujas condições
batem (força que sobrou, mesma origem ou não). É conta, não roteiro nem sorteio.

**Quem acaba** é o menos estável; empatados, o lado da causa; depois a linha mais nova. O id do save não entra na
conta, porque é sorteado por quem hospeda. O save do universo que acaba continua legível, com ficha
(`UniverseEnd`: população, quem escapou, mortos, moeda e bens que ficaram), e recusa visita com 409.

**Quem joga nunca fica no universo que acaba.** O corpo conduzido, o personagem do jogador e a família dele sempre
escapam; a partida segue no universo que ficou. Se os dois acabam, segue numa linha aberta do último instante antes do
começo, mesmo com o multiverso cheio. O personagem de quem está fora do jogo também escapa, e continua fora do mundo à espera do dono.

**Queda no meio.** O desfecho, quem perde e quem joga são gravados antes de alguém partir; cada etapa seguinte é repetível. Aberto num universo que
acabou (queda antes da troca, ou save dele pelo menu), o hospedeiro leva quem joga ao refúgio, achado pela seed; se for na virada do dia, também.

**A dívida do universo parado.** Vive-se em fatias durante as etapas, em segundo plano. O tamanho é dado (dias vezes pessoas), nunca o relógio, e a virada do
dia do aberto só vem depois da fatia: a história é a mesma em qualquer máquina. Enquanto ela vive, cada hora do aberto dura um pouco mais, com teto; só a última espera o que sobrar.
A fatia em curso fica no registro: fechar espera por ela, e depois de uma queda ela é vivida ao reabrir. O que não cabe no prazo adia a colisão (`Debt`).

**Ligada no mundo normal.** `"Multiverse": {}` já traz as causas padrão. Save anterior à #691 não tem o campo: fica
desligado e com o mesmo hash. `"Incursions": {"Enabled": false}` desliga.

## Alternativas rejeitadas
- **Somar os dois mundos num só**: ids, cidades, economia e histórico em conflito, e contraria a ADR-0008.
- **Simular os dois juntos durante a colisão**: dobra o custo por tick pelo mês inteiro.
- **Desfecho sorteado no prazo**: tiraria do jogador o efeito do que fez; o par "alguém age / ninguém age" exige conta.

## Consequências
- Positivas: um mecanismo só para acúmulo, vilão, artefato, máquina e admin; cenário novo não pede código.
- Negativas: o desfecho espera o universo de fundo viver até `Debt.WaitDays` dias, com o mundo aberto parado e o andamento à vista em `jobs`. Os prédios e estoques de um universo que acaba não passam: são a perda registrada.
- Guarda: `IncursionRulesTests`, `IncursionWorldTests`, `IncursionHostTests`, `MultiverseRoutesTests`.
