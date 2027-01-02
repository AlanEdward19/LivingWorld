# Travadas nas travessias de cidade (#1597)

## Resultado esperado

Ao andar na cidade, sair para o mundo e visitar outra cidade, o jogador
continua a mover o corpo e a câmera enquanto chega o que falta desenhar.
A previsão não muda o momento em que o motor confirma a troca de escopo.
A representação dos prédios, terreno, pessoas e corpos continua a mesma.

## Sequência

1. Medir uma referência de cena e registrar tempos de quadro e seus estágios.
2. Antecipar o pedido do escopo para onde o corpo anda. Reaproveitar a leitura
   na troca e limitar dados e pedidos especulativos.
3. Compartilhar o orçamento das filas de desenho e separar a retirada de
   prédios na passagem direta entre cidades. Manter o vizinho e o corpo certos.
4. Verificar com testes de direção, giro, retorno, validade e orçamento.
   Medir os caminhos que puder reproduzir e registrar cobertura e limites.

## Critérios

- Um corpo parado não antecipa outro escopo. Em movimento, sair, entrar e
  cruzar para outra cidade podem preparar o escopo de destino em avanço.
- A previsão é limitada pela projeção e pelo tempo de vida da resposta.
  No máximo um pedido de viagem ocupa memória além dos pedidos normais.
- A mesma resposta é usada na troca quando a identidade de visão coincide.
  Quando velha ou incompatível, a assinatura faz o caminho habitual.
- Trocas diretas também retiram os prédios anteriores em fatias. A planta
  destes prédios não entra no cálculo de vizinhos da cidade de destino.
- Uma fila que gasta seu tempo no quadro informa as outras. Testes de
  regressão não dependem da velocidade da máquina.
