# Desempenho em viagens de cidade (#1597)

## Mudanças

A cada 250 ms, o cliente pode projetar a trajetória pelas posições finas
que já desenhou. O pedido de viagem prepara um único retrato do escopo à
frente. A troca continua sendo decidida pela posição real. Um pedido
vencido ou mal-sucedido cai na assinatura normal, com o mesmo observador.
A consulta pode reutilizar até duas cidades recentes, limitadas a 512 mil
caracteres por resposta e 15 segundos de idade original.

Ao trocar diretamente de cidade, as plantas e os postes anteriores deixam o
índice imediatamente. A retirada visual ocorre nas fatias de saída.
A direção do movimento prioriza a fila de prédios. A malha, a distância de
visão e os materiais têm a mesma qualidade. A busca de pontes acompanha
o preparo das ruas do retrato. Adicionar água sob a ponte só ocorre quando
uma malha precisa realmente ser feita e faz parte do trabalho em segundo plano.

## Reproduzir

```bash
bash scripts/client-stress.sh --compare f1964fa58 --only stress,village,city --rounds 3
bash scripts/profile-city-travel.sh hero f1964fa58 3
bash scripts/profile-city-travel.sh free f1964fa58 3
```

Os percursos usam mundos e bancos descartáveis. O perfil da campanha usa
Elias. O mundo livre usa Cidade média com duas cidades adicionais. Andar e
correr enviam os mesmos comandos usados pelo jogador. A saída, a entrada,
a visita direta e a volta selecionam destinos fixos no mapa. O medidor
captura p50, p99, pior quadro visível, quadros acima de 33 ms e heap do Godot.
O log registra também a memória residente da API no fim da rodada.
`LW_CITY_SOAK_SECONDS=600` acrescenta dez minutos à rodada.
`LW_CITY_STRICT=1` reprova qualquer quadro acima de 33 ms.

## Primeiras medidas

No teste de cena estática, três pares no Windows e RTX 3050 deram 192,6 →
197,8 FPS em stress:500, 304,1 → 303,5 na vila e 219,7 → 221,6 na
cidade de 400. As chamadas de desenho medianas foram iguais. Essa medida
foi feita antes de mover o cálculo de pontes para o preparo do retrato.

Na primeira execução da campanha, houve quadros de mais de 150 ms no
movimento e de mais de 1 s de desenho numa entrada. Os picos incluíram
terreno, criação de prédios, renderização e entrega de respostas HTTP.
A meta de 33 ms e a memória após um percurso real de dez minutos seguem
em avaliação. O roteiro de visita troca a câmera entre escopos. A duração
dele não representa uma viagem completa de um personagem entre cidades.
