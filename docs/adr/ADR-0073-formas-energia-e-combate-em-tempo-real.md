# ADR-0073: formas, energia, mobilidade e combate de poder em tempo real

- **Status**: proposto
- **Data**: 2026-12-23
- **Decisores**: dono do projeto (issue #693, épico #687)

## Contexto
O motor de poderes (ADR-0010/0021/0040) descreve um poder por tokens, mas só agia por hora: sem forma, reserva, voo, projétil nem reação
de quem é atingido. O tempo fino (ADR-0050) já existe para andar e lutar. O jogador e o NPC precisam fazer o mesmo com o mesmo dado, o
mundo sem poderes não pode mudar de hash nem de custo, e nenhuma regra pode citar pacote, poder ou personagem.

## Decisão
1. **Uma entrada só.** Jogador, NPC e replay usam, carregam e trocam de forma por `PowerCommands`; a recusa cita o campo e não muda o mundo
   (nenhum estado, custo ou sorteio). A vontade de quem é conduzido pesa todos os que o uso machucaria, mire em alguém ou no chão.
2. **Preguiçoso e por evento.** Energia, altura e recarga são contas sobre o último acerto; fim de forma, pouso e impacto são eventos em ms.
   De hora em hora, só para portador vivo, confere perda, aprendizado, recarga e origens. Nada roda por passo fino. O rendimento da energia fica
   guardado com o saldo e só é regravado quando a pessoa muda de ação ou de lugar: cada trecho rende pelo que ela fez nele.
3. **Forma é estado do portador** (`PowerRuntime`, omitido quando vazio): muda tamanho, efeitos contínuos, poderes e reserva. A troca guarda
   a quantidade de energia (o que não cabe se perde; nada é criado); perder é o mesmo caminho de sair, com o motivo no evento.
4. **O golpe tem viagem.** Projétil, feixe e área miram na saída e resolvem na chegada: sair do caminho é esquiva; parede e corpo no meio param o
   tiro; o disparo já solto chega mesmo que o autor morra; dormir ou ser preso durante o preparo o perde.
   **Todo dano passa por um caminho** (`PowerCombat`): alcance, linha de visão, guarda, resistência, mágoa, testemunha, caso e morte por
   `Violence`, também para os efeitos antigos de dano direto (`combat.strike`, `npc.health:-n`, `transfer.*:from-target`).
5. **Prédio ferido entra na obra que já existe**: dano em milésimos, reparo com horas, material e salário, pago por dono ou cidade. O dinheiro
   só muda de mão. Quem danifica responde por `CrimeKind.Damage`, no valor do reparo, contra o dono (ou a cidade); a casa própria não abre caso.
   Desabar, interditar e despejar ficam para depois (#754).
6. **Conduta sai de traços, cultura e fama.** O NPC usa (revide), protege (vai contra quem feriu alguém de quem gosta), foge pelo ar ou esconde.
   Esconder só existe onde alguma regra cultural tem `Reaction`; quem vê reage uma vez por dia, e a justiça, as brigas e os vínculos já leem isso.
7. **Origem é dado** (`Extraordinary.Origins`, opcional): objeto que dá poder é um `CraftedItem` comum (casa dona, desgaste, queda, achado, furto);
   ambiente é gravidade e estrela lidas num ponto só (`PowerBody.EnvironmentOf`, que o cosmo troca depois); emissor enfraquece o vulnerável
   e acumula dose em qualquer pessoa, pesada pelo gene de ritmo e barrada pelo genótipo.

8. **Quem começou fica guardado no corpo** (`CombatState.Aggressors`, até oito, por 60 s): defesa é devolver em quem está ali. O último golpe
   recebido não basta: apagava o primeiro agressor e fazia de quem começou um defensor.
9. **Fora do jogo o tempo do corpo não anda** (#63): na volta, tudo que tem hora anda o tempo da ausência e os eventos são marcados de novo.

## Alternativas consideradas
- Um sistema por passo fino — custo por NPC-tick com ou sem poder; recusado pelo teto do épico.
- Rotas ou regras próprias do jogador — duas verdades para o mesmo descritor.
- Inventário novo para artefato — repetiria dono, desgaste, queda e furto que a invenção e o crime já têm.
- Dano aplicado na saída do tiro — esquivar não existiria.
- Guardar a energia a cada segundo — escrita e hash sujos sem mudança de decisão.

## Consequências
- **Positivas**: capacidade nova é dado; cada bloco ausente mantém hash e custo; o cliente recebe `power {...}` pronto para animar.
- **Negativas / trade-offs**: a fraqueza e a dose têm resolução de uma hora (e do instante do uso); o objeto no chão exige a invenção ligada; o
  poder que mira alguém não aparece mais no ócio do NPC, só na briga; o dano direto antigo, que atingia de qualquer distância e sem culpa, agora
  pede o alcance do braço e responde como golpe.
- **Follow-ups**: ligar `EnvironmentOf` ao cosmo (#688); cadeia completa de chegada e descoberta (#697); prédio que desaba e despeja (#754).
