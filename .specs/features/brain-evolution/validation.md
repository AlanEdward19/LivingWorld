# Verificação independente da #1546

PASS para os três comportamentos exercitados pelo sensor.
Intervalo revisado `f72d89985..1e854fa3c`.
Critérios extraídos de `docs/domain/brain-evolution.md`.
A revisão usou um worktree isolado no commit final.

## Provas

- Coleta do mundo. WorldLifetimeTests verificou a referência fraca após um dia.
  Recolocar o mundo em _lastValue fez o teste falhar em Assert.False.
- Seleção. BrainEvolutionReport verificou melhoria do parâmetro sintético,
  repetição com a mesma seed, releitura das regras e desempate a favor da base.
  Inverter a ordem de seleção fez o teste falhar.
- Ensino. FamilyObservationTests verificou o valor 80 para a atividade observada,
  a ausência de transferência para outra atividade e o efeito do resultado negativo.
  Zerar a expectativa transmitida fez o teste falhar em Assert.Equal.
- Filtro aplicado com `bash scripts/test.sh --project longrunning --filter`
  incluindo as três classes. A execução original passou nos quatro métodos.
  Com as três mutações simultâneas houve três falhas nos métodos correspondentes.
  O quarto método, Train, retorna sem trabalho quando LW_EVOLVE_OUT está ausente.
  Nenhuma mutação foi aplicada ao worktree da tarefa.

## Alcance e lacunas

- A revisão estática confirmou a cópia do excedente de habilidades, a troca das
  chaves nos caches e o uso de seeds separadas para treino e validação.
- A agregação preserva o padrão se faltar melhoria estrita na validação.
  Recomenda-se testar esse predicado diretamente e exercitar Observe com
  criança dormindo, acordada e longe do cuidador.
- As medições de custo, FPS, tamanho do ZIP e evolução de 360 dias são as
  registradas pelo autor. Esta revisão não as repetiu nem certifica o CI.

## Nova verificação até `2e0f756ea`

A segunda rodada usou a opção de cenário no sistema diário.
Os dez testes passaram. As três mutações em uma cópia isolada produziram
quatro falhas esperadas, cobrindo empate no treino e na validação, ensino
desligado e criança dormindo. A cópia foi removida após a verificação.
