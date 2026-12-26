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
pela mesma cápsula de um viajante (quem morre de uma queda ao partir fica entre os mortos de lá), e o universo de onde saíram se fecha.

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
Nos últimos `Debt.LeadDays` dias o mundo parado é montado antes (nada disso entra na história, e a virada não espera). Repartir por outros dias o que ele vive foi testado e recusado: quem passa de lá para cá chegaria noutra data.
A fatia em curso fica no registro: fechar espera por ela, e depois de uma queda ela é vivida ao reabrir. O que não cabe no prazo adia a colisão (`Debt`).

**O fim ao lado do aberto, e a fuga em levas.** O mundo aberto não espera o outro acabar. A decisão é conta de registro, na virada do dia (`SettledElapsedMs`); mortes, partidas e a ficha
correm ao lado até a virada seguinte. Se quem acaba é o aberto, só a casa de quem joga passa na hora, para um refúgio que a véspera já deixou montado. Os outros chegam em levas, com tamanho e
espaço no dado (`Flight`) e a hora fixada na partida: a história não depende da máquina, do ritmo nem de quem olha. Até a fuga inteira estar gravada em quem recebe, o registro guarda todos como
a caminho: depois de uma queda, a leva se repete, e o id da travessia impede que alguém chegue duas vezes.

**Ligada no mundo normal.** `"Multiverse": {}` já traz as causas padrão. Save anterior à #691 não tem o campo: fica
desligado e com o mesmo hash. `"Incursions": {"Enabled": false}` desliga.

## Alternativas rejeitadas
- **Somar os dois mundos num só**: ids, cidades, economia e histórico em conflito, e contraria a ADR-0008.
- **Simular os dois juntos durante a colisão**: dobra o custo por tick pelo mês inteiro.
- **Todos chegarem no mesmo instante**: com mil pessoas, o mundo aberto ficava parado por dezenas de segundos.
- **Desfecho sorteado no prazo**: tiraria do jogador o efeito do que fez; o par "alguém age / ninguém age" exige conta.

## Consequências
- Positivas: um mecanismo só para acúmulo, vilão, artefato, máquina e admin; cenário novo não pede código.
- Negativas: quem escapa passa até um dia e as horas das levas a caminho, fora dos dois mundos. Os prédios e estoques de um universo que acaba não passam: são a perda registrada.
- Guarda: `IncursionRulesTests`, `IncursionWorldTests`, `RefugeeWaves691Tests`, `IncursionHostTests`, `MultiverseRoutesTests`.
