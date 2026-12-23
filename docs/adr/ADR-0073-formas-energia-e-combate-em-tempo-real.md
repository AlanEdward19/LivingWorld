# ADR-0073: formas, energia, mobilidade e combate de poder em tempo real

- **Status**: proposto
- **Data**: 2026-12-23
- **Decisores**: dono do projeto (issue #693, épico #687)

## Contexto
O motor de poderes (ADR-0010/0021/0040) descreve um poder por tokens, mas só agia por hora: sem forma, reserva, voo, projétil nem reação
de quem é atingido. O tempo fino (ADR-0050) já existe para andar e lutar. O jogador e o NPC precisam fazer o mesmo com o mesmo dado, o
mundo sem poderes não pode mudar de hash nem de custo, e nenhuma regra pode citar pacote, poder ou personagem.

## Decisão
1. **Uma entrada só.** Jogador, NPC e replay usam, carregam e trocam de forma por `PowerCommands`; a recusa cita o campo e não muda o mundo.
2. **Preguiçoso e por evento.** Energia, altura e recarga são contas sobre o último acerto; fim de forma, pouso e impacto são eventos em ms.
   De hora em hora, só para portador vivo, confere perda, aprendizado, recarga e origens. Nada roda por passo fino.
3. **Forma é estado do portador** (`PowerRuntime`, omitido quando vazio): muda tamanho, efeitos contínuos, poderes e reserva. A troca guarda a
   fração cheia da reserva; perder é o mesmo caminho de sair, com o motivo no evento.
4. **O golpe tem viagem.** Projétil, feixe e área miram na saída e resolvem na chegada: sair do caminho é esquiva; parede para o tiro.
5. **Prédio ferido entra na obra que já existe**: dano em milésimos, reparo com horas, material e salário, pago por dono ou cidade. O dinheiro
   só muda de mão. Desabar e despejar ficam para depois.
6. **Conduta sai de traços, cultura e fama.** O NPC usa (revide), protege (vai contra quem feriu alguém de quem gosta), foge pelo ar ou esconde.
   Esconder só existe onde alguma regra cultural tem `Reaction`; quem vê reage uma vez por dia, e a justiça, as brigas e os vínculos já leem isso.
7. **Origem é dado** (`Extraordinary.Origins`, opcional): objeto que dá poder é um `CraftedItem` comum (casa dona, desgaste, queda, achado, furto);
   ambiente é gravidade e estrela lidas num ponto só (`PowerBody.EnvironmentOf`, que o cosmo troca depois); emissor enfraquece o vulnerável
   e acumula dose em qualquer pessoa, pesada pelo gene de ritmo e barrada pelo genótipo.

## Alternativas consideradas
- Um sistema por passo fino — custo por NPC-tick com ou sem poder; recusado pelo teto do épico.
- Rotas ou regras próprias do jogador — duas verdades para o mesmo descritor.
- Inventário novo para artefato — repetiria dono, desgaste, queda e furto que a invenção e o crime já têm.
- Dano aplicado na saída do tiro — esquivar não existiria.
- Guardar a energia a cada segundo — escrita e hash sujos sem mudança de decisão.

## Consequências
- **Positivas**: capacidade nova é dado; cada bloco ausente mantém hash e custo; o cliente recebe `power {...}` pronto para animar.
- **Negativas / trade-offs**: a fraqueza e a dose têm resolução de uma hora (e do instante do uso); o objeto no chão exige a invenção ligada; o
  poder que mira alguém não aparece mais no ócio do NPC, só na briga.
- **Follow-ups**: ligar `EnvironmentOf` ao cosmo (#688); cadeia completa de chegada e descoberta (#697); prédio que desaba e despeja.
