# Cliente Godot: medições de desempenho por entrega (4)

> Parte do [README](../README.md). Continuação de [desempenho-por-pr-3.md](desempenho-por-pr-3.md) (cheio, 100 linhas).
> Piso e método: [desempenho.md](desempenho.md).

- #615 (a pessoa onde o motor a tem, e o corpo de quem morreu fica caído): 2026-12-26 (windows, RTX 3050, pareado, 8 pares) contra `2629861616` (origin/main).
  Alta: praça 169,1 → 166,5 FPS (−1,5%), p1 132,6 → 134,2; stress:500 325,6 → 329,2, p1 177,9 → 179,3. Baixa: praça 176,8 → 174,6 (−1,2%), p1 140,8 → 136,1
  (−3,4%, 1/8 pares abaixo); stress:500 351,1 → 348,1, p1 187,8 → 185,9. Memória igual (410 e 296 MB); sem regressão. Motor: 1,535 → 1,548 µs por NPC-tick (ruído), mesma alocação.
- Medidas que faltavam na placa de verdade: 2026-12-26 (windows, RTX 3050, 8 pares alternados por cenário; cada junção contra o pai dela, com o medidor daquela época).
  - #828, casa por dentro em `2a22d2dca4`, 8 rodadas, a mesma cena em todas: 280,8/282,4/279,9/286,2/286,3/279,4/290,8/286,4 FPS (mediana 284,3); p1 201,1 (166,5 a 208,8);
    pior quadro 12,7 ms; 650 draws. O piso passa de 55/50, que era do mapa, para 255/170.
  - #794, a mesma cena pelo delta → pelo relógio (`d138e4cd16`, 16 pares: a queda do p1 pediu confirmação): a **média segue comparável** (Cidade 176,6 → 176,6; Vila 236,3 →
    226,0, 5/16 pares abaixo). O **p1 antigo não**: pelo delta ele sai em degraus (165,0 nas 16 rodadas da Cidade) e fica acima do real: Cidade 165,0 → 147,8
    (−10,5%, 16/16 pares), Vila 200,0 → 157,6 (−21,2%, 10/16). Não compare p1 de antes da #794 com o de depois.
  - #655, a câmera que não entra em prédio (`6619b332a6`, PR #699): stress:500 252,9 → 252,1; Vila 227,1 → 226,9, p1 184,2 → 182,6; Cidade 241,1 → 240,4, p1 183,2 → 185,2;
    praça 153,1 → 154,2, p1 123,4 → 123,0. Sem regressão. `gameplay-reel.sh` completo em `2a22d2dca4`: `camera_na_parede=0` nas 11 cenas conferidas e nos 9 trechos entre elas.
  - #546, a partida (`af9d5116d6`, PR #791; p1 ainda pelo delta): stress:500 58,5 → 58,5 (com vsync); Vila 242,1 → 243,4, p1 210,8 → 215,0; Cidade 177,1 → 177,2, p1 165,0 → 165,0;
    praça 186,1 → 185,5, p1 180,0 → 180,0. Sem regressão. Abertura no Windows em `2a22d2dca4` (`client-open.sh`, mediana de 10): **ociosa 2892 ms** (projeto vazio
    2070; parte do jogo **822**) e **carregada 6386 ms** (vazio 5077; parte do jogo **1309**).
  - #546, **alvo**: a parte do jogo, isto é, a mediana até o título menos a do projeto Godot vazio da mesma rodada: **≤ 1000 ms ociosa e ≤ 1500 ms carregada**. Cumprido no
    Windows com as medidas acima. Os alvos de antes (total ≤ 2500 e ≤ 4000) vieram do Linux, onde o vazio leva ~570 e ~1000 ms; aqui o vazio sozinho já leva 2070 e 5077.
    `client-open.sh` sai 1 acima do alvo e segue imprimindo o total.
  - #694, os quatro mundos de herói pelo menu, 3 vezes cada: do clique em Criar ao corpo jogável, 7,2 a 8,0 s (4 s são esperas do roteiro). Dentro da casa, sem vsync, 144 a 186 FPS.
- #1320 (o mundo mais vivo, PR #1337): 2026-12-29 (windows, RTX 3050, 5 pares alternados, em `33c9b2206f`) contra `67ffe8a44c` (main `9428867f94` com o passo novo da praça).
  Antes dos pares, a main sozinha em 5 rodadas variou 1,3% (stress), 1,1% (Vila), 2,6% (Cidade), 0,4% (praça) e 4,9% (casa). FPS e p1, main → ramo:
  - **Padrão**: stress:500 143,1 → 142,2 (−0,6%); Vila 216,6 → 226,2 (+4,4%), p1 172,9 → 187,5; Cidade 218,4 → 217,9 (−0,2%), p1 168,5 → 172,4; praça 176,8 → 174,4
    (−1,4%), p1 139,8 → 137,8 (−1,4%); casa 289,6 → 282,9 (−2,3%), p1 208,0 → 210,3. Desenhos: Vila 1408 → 1366, Cidade 717 → 676, praça 747 → 688, casa 649 → 658.
  - **Árvores em "Simples"**: stress:500 142,9 → 142,5; Vila 218,5 → 226,5; Cidade 218,4 → 219,4; praça 177,0 → 175,4 (−0,9%).
  - **Rua com olho de gente** (`photoeye:street`, grande-metropole, fora da bateria): 209,3 → 204,2 (**−2,4%**), p1 164,9 → 163,4; outra rua 173,7 → 170,9 (−1,6%), p1 −2,0%.
  - A praça agora é sempre a mesma cena; os números dela de antes desta entrega comparavam cenas diferentes e não servem de base.
