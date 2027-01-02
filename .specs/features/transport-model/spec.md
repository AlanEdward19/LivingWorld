# Maquetes para prever viagens de carga (#1556)

## Situação

Quem trouxe menos mantimentos do que precisava pode tentar inventar um jeito
de fazer menos viagens. O motor já produz essa frustração, registra o material
que a pessoa conhece e monta alternativas no espaço de peças e junções.
A primeira função nova usa uma maquete como instrumento de previsão.

## Comportamento

A pessoa considera a maquete durante uma tentativa normal de invenção.
Precisa de necessidade de carga por terra, habilidade de fabricação, um desenho plausível e uma
alternativa, material e tempo para testar. A opção do cenário pode
desligar o recurso. A construção passa pela bancada e cobra recursos como um
protótipo. Abandono perde as horas e parte já usada; a casa pode tentar de novo.

A maquete usa contadores para representar quem carrega, a carga que falta
e quantas idas e voltas cada alternativa exigiria. Cada rodada tem tamanho
limitado. As entradas são o que a pessoa aprendeu com suas compras, sua força
e sua crença sobre o material. O resultado orienta qual peça fabricar em
tamanho real. A fabricação e uso ainda podem contrariar a previsão.

## Critérios de aceite

- Nenhuma maquete pronta é colocada no cenário. Um NPC com necessidade e
  meios leva um veículo gerado pelo motor à bancada para compará-lo a outro
  desenho ou ao transporte a pé.
- A mesma sequência de alternativas, com e sem a maquete, pode escolher
  uma peça diferente. O modelo executa uma quantidade limitada de passos.
- Falta de material e interrupção da bancada impedem a conclusão. Abrir,
  encerrar e iniciar o protótipo escolhido preservam autoria e causa.
- Replay e save no meio da bancada mantêm a escolha. Uma prova que não
  se completa sai pelo descarte existente da bancada.
- Repetir cenários em várias seeds. Medir CPU, alocações e hash com a opção
  desligada e ligada, e publicar as condições em que houve uso.

## Sequência

1. Modelo limitado de viagens e fabricação, com teste de consumo da previsão.
2. Integrar à bancada e à escolha de desenho, com opção de desligamento.
3. Comparar seeds, replay e custo. Registrar resultados e seguir fluxo de PR.
