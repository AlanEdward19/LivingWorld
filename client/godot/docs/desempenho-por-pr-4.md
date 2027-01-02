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
- #1320 (o mundo mais vivo, PR #1337): 2026-12-29 e 30 (windows, RTX 3050, máquina dividida com outros trabalhos), pares alternados contra a main `76fcf31670` com os passos de
  foto. Limite: −3% no FPS e −5% no p1. Mediana dos pares, FPS / p1:
  - **Dentro**: praça 17h −2,0% / −0,3% e 21h −1,4% no FPS; rua 21h −1,5% / −2,0% e outra rua −0,9% / −2,1%; rio com vista rasante −2,6% / 0,0% (placa 2,18 → 2,46 ms).
  - **Fora**: atrás das casas do rio-largo −5,2% / −6,2% (458 → 435 FPS, 153 → 169 desenhos: árvores e capim); rua 17h −3,8% / −6,1% e outra rua −3,0% / −9,9% (4 pares).
  - Rua 17h com a fila de poses repartida (como na #1347), 3 pares: +3,6% / +18,5% e +2,1% / +3,7%. A main oscilou de 165 a 203 FPS na mesma cena: a diferença entre as duas
    rodadas é mais da máquina que do código. Os efeitos daqui somam 0,04 a 0,05 ms de script por quadro na rua; os quadros lentos são pessoas e desenho, também na main.
  - Rio "Médio": +0,4 ms de placa; por isso a fábrica usa a água "Simples". O que a casa esconde ainda se desenha: corte por oclusão na #1322.
  - Primeira entrada fria: ~3 s parados também na main (#1389). A praça é sempre a mesma cena; os números dela de antes desta entrega não servem de base.
- #1188 (corpo novo das pessoas, ligado de fábrica), contra o mesmo código sem os corpos (`066756e132`), ordem sem/com/com/sem, média / 1% mais lento:
  - Praça +7,0% / -2,0%; colada nas pessoas +4,7% / +1,6%; isométrica +0,8% / +1,4%. Um par anterior reprovou (praça 173 → 151 FPS), com carga de fora provável, não provada.
  - Memória de vídeo na praça, mediana de 10 aberturas por lado: 187,39 → 189,78 MB (+1,3%, limite +3%). A placa reserva em degraus de uns 5 MB, que mudam de abertura para abertura:
    um bloco anterior, de 6 por lado, deu +3,3% por causa deles.
  - Borrão da lente em quem corre com poder: +0,06 a +0,09 ms por quadro em 4 pares (`speed_shots.gd -- <pasta> medir-lente`); por isso ele fica desligado nessa corrida.
- **#1361, o velocista em cena (PR #1416)**, Campina do Poente, 1280x720, sem vsync, cada lado com o próprio motor:
  - Parado na mata, 7 pares: 237,9 → 239,7 FPS (p1 175,3 → 177,9). Correndo a ~145 m/s, 7 pares de 1,7 s: 200,8 → 202,1 FPS, mas p1 121,6 → 111,2 (-8,6%, 6 de 7 pares abaixo).
  - O p1 de uma corrida são 3 ou 4 quadros; medido de novo com 12 corridas por lado e os quadros juntos (~3.000): 207,0 → 209,4 FPS e p1 117,4 → 113,0 (-3,7%, limite -5%).
  - Motor: 0,994 de CPU e 1,000 de alocação (o carro sólido muda 3 dos 16 mundos comparados); a primeira versão da regra do carro deu 1,060 e encarecia o passo em 12% a 20%. Agora o passo fica em 9,5 → 9,7 µs, com os mesmos bytes.
- #1419 (os braços de quem anda), 5 pares alternados contra `57b0244e80`: `stress:500` 129,4 → 130,1 FPS (+0,5%, sem regressão), 264 chamadas de desenho dos dois lados.
- #1546 (habilidades e retenção de mundos), Windows, Godot 4.7, RTX 3050 Laptop, três rodadas por versão de `stress:500`. Mediana 176,2 → 178,0 FPS e p1 37,6 → 35,0. Cliente idêntico. Medida na etapa de habilidades, com carga variável na máquina (44,7 a 189,1 FPS na base). Não demonstra ganho gráfico.
  - Motor contra `f72d89985` após ajustar também os caches, 500 pessoas, três pares, medianas 1,211 → 1,137 µs/NPC-tick e 21.701 → 21.166 bytes/tick. Mesmo hash nas seis execuções. [Experimento e limites](../../../docs/domain/brain-evolution.md).
- #1554 (expectativas e habilidades), Windows, Godot 4.7, RTX 3050 Laptop, três rodadas por versão contra `781aeae30`. Em `stress:500`, mediana 214,4 → 210,2 FPS (−2,0%), p1 40,9 → 41,7, p5 143,9 → 147,1. Cliente idêntico, variação dentro de 3%.
  - 1.000 NPCs, três pares, medianas 0,934 → 0,911 µs/NPC-tick e 34.350 → 33.955 bytes/tick, mesmo hash nos seis mundos. Com revisão adaptativa em três pares separados, 0,928 → 0,924 e 34.350 → 33.933. [Limites da opção](../../../docs/domain/npc-autonomy.md).
- #1555 (relatos de preço em disputa), motor Windows contra `81d8cc2c9`, 1.000 NPCs e três pares. Medianas 1,068 → 1,004 µs/NPC-tick e 34.052 → 34.052 bytes/tick. Mesmo hash e 14.748 bytes de snapshot por vivo nos seis mundos medidos. Godot 4.7, stress:500 com uma API por braço, 3 pares alternados. 190,7 → 187,9 FPS (−1,5%, tolerância de 3%), p1 40,1 → 39,6, 64 chamadas de desenho nos dois lados.
- #1556 (maquetes de carga), Windows, 1.000 NPCs e três pares contra `091a87e83`. Opção desligada, 0,997 → 0,995 µs/NPC-tick, 34.056 bytes/tick e mesmo hash nos seis mundos. Em três pares na mesma árvore com carga física, alternar de desligado para ligado deu 1,009 → 1,014 µs/NPC-tick e 34.561 bytes/tick dos dois lados. Godot 4.7, três pares de stress:500 alternados, 144,8 → 145,6 FPS (+0,6%), p1 27,7 → 31,2. Mesmas chamadas de desenho.
