# Desempenho em viagens de cidade (#1597)

## Mudanças

A cada 250 ms, o cliente pode projetar a trajetória pelas posições finas
que já desenhou. O pedido de viagem prepara um único retrato do escopo à
frente. A troca continua sendo decidida pela posição real. Um pedido
vencido ou mal-sucedido cai na assinatura normal, com o mesmo observador.
A consulta pode reutilizar até duas cidades recentes, limitadas a 512 mil
caracteres por resposta e 15 segundos de idade original. A recuperação
de uma lacuna sem replay útil sempre pede um retrato novo.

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

Na campanha, em três pares, a cena após o percurso teve mediana de
76,7 → 77,1 FPS e p1 de 69,4 → 67,6 FPS. O p99 da entrada passou de
104,7 → 95,5 ms e o das visitas diretas de 127,7 → 124,0 ms. Na saída,
o p99 subiu de 66,5 → 74,1 ms e o pior quadro caiu de 263,7 → 200,2 ms.
A volta ficou em 82,5 → 84,2 ms. A meta de 33 ms segue aberta.

O comando de movimento percorreu distâncias diferentes em pares da
campanha. O p99 do roteiro de movimento, inclusive 46,1 → 56,2 ms em
velocidade máxima, não isola o custo da mudança. Faltaram amostras
pareadas com voo confirmado. A visita troca a câmera entre escopos.
O tempo desse roteiro não representa uma viagem física completa.
A memória após um percurso de dez minutos segue em avaliação.

No mundo livre, em três pares, a mediana foi de 234,2 → 236,4 FPS.
Andar, correr, sair e voltar tiveram zero quadros acima de 33 ms.
A entrada chegou a 34,1 ms e a visita direta a 35,8 ms na mediana dos
piores quadros, acima dos 26,4 e 29,2 ms da base. O p99 da entrada foi
de 13,2 → 15,0 ms. O heap ao fim da entrada ficou em 484,0 → 483,9 MiB.
