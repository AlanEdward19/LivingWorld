# Cliente Godot: medições de desempenho por entrega (3)

> Parte do [README](../README.md). Continuação de [desempenho-por-pr-2.md](desempenho-por-pr-2.md) (cheio, 100 linhas).
> Piso e método: [desempenho.md](desempenho.md).

## #574 (AD-395): Opções de Gráficos, FPS por opção

Máquina de referência (RTX 3050, monitor 5120×1440, 59 Hz), Cidade (400, `grande-metropole`) na vista da cidade, sem vsync, API
própria. Medida **intercalada na mesma sessão** (passo `gfx:` do `--steps`): 5 ciclos, cada ciclo mede todas as opções por 3 s
em ordem girada; a tabela traz a mediana das 5 amostras (FPS médio, p1 e tempo de GPU por quadro). A máquina é dividida com
outros agentes: medir uma opção por rodada separada (o `client-stress.sh` com `LW_STRESS_CITY_STEPS`) deu 70–190 FPS na mesma
opção; intercalada, o ruído cai em todas as opções por igual.

**Janela 1600×900 (o padrão do projeto).** A cena fica limitada pela CPU (~5 ms por quadro) e a GPU sobra (3,6 ms): as
opções baixam o tempo de GPU, mas quase não mexem no FPS.

| Opção | FPS | p1 | GPU ms/quadro |
| --- | --- | --- | --- |
| Padrão (sombras altas, escala 100%) | 209,0 | 144,0 | 3,57 |
| Sombras desligadas / baixas / médias | 212,6 / 194,6 / 190,6 | 143,7 / 141,4 / 133,7 | 2,53 / 3,19 / 3,53 |
| Escala 3D 85% / 75% / 50% | 187,1 / 189,9 / 200,7 | 120,0 / 132,5 / 135,0 | 3,48 / 3,31 / 2,97 |
| Janela 1280×720 / 1920×1080 | 184,0 / 193,9 | 120,0 / 119,5 | 3,16 / 4,00 |

**Tela cheia (5120×1440, a resolução do monitor).** Aqui a GPU manda e as opções sobem o FPS de verdade:

| Opção | FPS | p1 | GPU ms/quadro |
| --- | --- | --- | --- |
| Janela 1600×900 (referência) | 186,2 | 152,6 | 4,34 |
| Tela cheia, padrão | 92,8 | 65,8 | 9,45 |
| Sombras desligadas / baixas / médias | 124,6 / 116,2 / 105,3 | 85,0 / 90,0 / 92,1 | 6,75 / 7,21 / 8,12 |
| Escala 3D 85% / 75% / 67% / 50% | 77,2 / 112,3 / 139,3 / 146,4 | 66,0 / 75,3 / 110,0 / 120,0 | 10,99 / 7,55 / 6,15 / 5,67 |

Escala 3D menor sobe o FPS medido: 67% dá +50% e 50% dá +58% em tela cheia. A 85% o FSR 1 (duas passadas na resolução de
saída) custa quase o que poupa; a amostra mediana ficou abaixo do padrão (um ciclo de 15 ms de GPU por carga alheia).
**Padrão escolhido**: sombras altas e escala 100% (o que o jogo sempre teve), janela 1600×900: o piso da Cidade (média ≥ 90,
p1 ≥ 50) passa na janela (209) e em tela cheia (92,8; p1 65,8); quem tem placa modesta ou monitor grande baixa a escala.

Sem regressão com o padrão (`client-stress.sh --compare`, 5 pares + 5 de confirmação, contra `b5a4fc2c`): stress:500 58,6 → 58,6;
Vila (150) 170,9 → 185,1 (p1 107,2 → 112,7); casa aberta 59,3 → 59,6 (p1 40,8 → 55,1); Cidade (400) 124,0 → 144,8 (p1 75,0 → 80,0);
draws iguais (stress 75, Vila 1523, casa 142); veredito "sem regressão". O padrão não muda nada no quadro (as medidas `--steps`
nem leem as preferências); a diferença é ruído da máquina dividida. Por quadro, o jogador lê as teclas de um dicionário em cache
(`PlayPrefs.step_keys`), sem alocar.

**#557 (AD-396, ano a partir de 1):** `client-stress.sh --compare --rounds 3` contra a main: stress:500 58,2 → 58,1; Vila (150) 92,7 → 91,6 (6 pares, 3 abaixo: ruído); casa 60 → 60;
Cidade (400) 73,8 → 79,7 (abaixo do piso 90 nos dois lados: máquina dividida). Sem regressão; a mudança só formata texto ao chegar um status.

**#591 (AD-400, gravação de gameplay):** `client-stress.sh --compare --only village,stress --rounds 3` contra `70f04918`: stress:500 13,2 → 13,4;
Vila (150) 200,0 → 209,0 (p1 102,7 → 165,0). Sem regressão; o stress ficou abaixo do piso 50 **nos dois lados** (máquina dividida com outros 2
agentes, 13 FPS na main também: exit 1 só pelo piso). No jogo a mudança é uma divisão por 1,0 em `hours_per_second` a cada status; o resto só roda com `--steps`.

**#561 (AD-399, quadros residuais):** `client-stress.sh --compare` (5 pares) contra `70f04918`: Vila (150) 213,8 → 218,1; Cidade (400)
214,0 → 216,0; praça 158,5 → 154,3 (−2,6%, dentro dos 3%); stress:500 13,3 → 13,1 e casa 12,8 → 13,1 (os dois lados presos a ~13 FPS
com vsync na máquina dividida: piso abaixo igual na base). Sem regressão; motor intocado (custo por NPC-tick igual).

**#589/#538 (AD-398, corpo sem atravessar chão e móvel):** `client-stress.sh --compare` (5 pares, máquina dividida com outra medida)
contra `1987fcaf`: Vila (150) 159,0 → 180,4; Cidade (400) 97,0 → 141,1; stress:500 13,2 → 13,4 e casa 13,0 → 12,9 (os dois lados
presos a ~13 FPS). A praça (câmera de gente) caiu na 1ª medida: o rig consultava o chão 3 vezes a mais por pose e assentava a barra
sem saia. Com `NpcActor.ground_flat` (rua plana pula as consultas) e a barra só em quem veste saia, `--only praca` contra `99a1d605`:
88,4 → 88,0 (−0,5%; p1 62,7 → 60,0, 3/5 pares abaixo, dentro dos 5%): sem regressão. Motor intocado (custo por NPC-tick igual).
Na retomada (#612, 2026-12-21, sob a trava única de FPS, 20 pares contra `df34251b`) a praça media −3,5% (13/20 pares abaixo): a saia
(~3,5 µs por pose) e as perguntas repetidas à sonda e ao uso. Com a saia solta sem conta nem escrita no nó e as flags guardadas na troca,
10 pares contra `4b1bba6d`: 168,0 → 167,4 (mediana dos deltas por par −0,4%; p1 151,5 → 153,9, mediana +0,0%): sem regressão.

**#593/#599/#602 (AD-402, textos ao jogador):** `client-stress.sh --compare --only village,praca --rounds 3` contra `99a1d605` (máquina dividida, pares
alternados): Vila (150) 229,1 → 224,7 (−1,9%; p1 180,0 → 180,0); praça 157,4 → 150,5 (−4,4%, 1 de 3 pares abaixo; p1 108,0 → 110,0; pior quadro
18,1 → 13,3 ms); draws 1513 → 1515 e 597 → 597; pisos ok. Sem regressão. Por quadro nada mudou: o aviso de ocupado sai no máximo a cada 2,5 s;
o motor só muda no comando `go` do jogador, fora do caminho por NPC-tick.

**#618 (AD-407, Esc da conversa e pulo):** nada por quadro mudou (o guia só é consultado quando chega uma tecla; a roda do "ir até" só
no fim da barra). `client-stress.sh --compare --only village --rounds 8` contra `1301fc08`, sob a trava única, mas com `verify.sh` e
medidas de custo de outros agentes no meio da série: Vila (150) 150,9 → 110,4 de mediana (as duas pontas caíram de ~190 para ~100 com a
máquina cheia; deltas por par de −37% a +14%, mediana −9,2%, 4/8 abaixo; p1 mediana dos pares +1,4%); draws 1516 → 1516; piso ok;
veredito do script: sem regressão. Motor: `Walk` de rumo zero não encerra o pulo; custo por NPC-tick 2,152 → 2,151 µs (alocação +0,08%).
#633/#635/#643 (aviso de "Sem personagem" compacto, janelas do observador encaixadas, fundo da roda de uso): 2026-12-21 (windows, pareado, 8 pares alternados, tolerância 3% na média e 5% no p1) contra `1301fc08` (origin/main): casa aberta `perf:5` 60,0 → 60,0 FPS (p1 60,0 → 60,0, 0/8 pares abaixo), Praça da Cidade (400) às 17h 157,1 → 155,9 FPS (−0,8%, 1/8 abaixo; p1 113,0 → 111,8, 3/8 abaixo), draws iguais: sem regressão, pisos ok.
#627/#616 (ida ao lugar do uso e rearranjo na célula no passo da pessoa; nada por quadro: só na entrada/saída da célula e no início da ida): 2026-12-21 (windows, pareado, 8 pares alternados, tolerância 3% na média e 5% no p1) contra `1301fc08`: casa aberta `perf:5` 60,0 → 60,0 FPS (0/8 abaixo), Praça 88,2 → 83,2 (4/8 abaixo, máquina carregada; sem regressão pelo script); confirmação contra `ffa4990c`: Praça 161,7 → 158,6 (−1,9%, 3/8 abaixo), p1 115,0 → 104,1 (4/8 abaixo): sem regressão.

- #644: 2026-12-22 (windows, pareado, 8 pares alternados (+8 de confirmação no cenário com queda), tolerância 3% na média e 5% no p1) contra `c05f2d16` (origin/main): Vila (150) vista da cidade média 225,4 → 226,8 FPS (0,6%; sem regressao), p1 161,8 -> 167,3 (3,5%, 2/8 pares abaixo: sem regressao), draws 1516 → 1516, pior quadro 10,7 → 8,9 ms, piso ok.
#598 (olho da 1ª pessoa fora do painel da parede, `clear_of_walls` por quadro; casa sem esmaecer perto do olho do corpo): 2026-12-22 (windows, pareado, 8 pares alternados, tolerância 3% na média e 5% no p1), casa em 1ª pessoa sem vsync (`cam:first;novsync;perf:5`) contra `c05f2d16`: 586,2 → 588,8 FPS (+0,4%, 0/8 pares abaixo; mediana dos deltas pareados −0,3), p1 510 → 510, draws 109 → 109; Praça da Cidade (400) contra `ffa4990c`: 164,1 → 163,2 (−0,6%, 1/8 abaixo; p1 123,1 → 118,7, 4/8 abaixo); veredito do script: sem regressão. Uma 1ª rodada da casa com a máquina dividida (testes .NET de outro agente) oscilou 300–590 FPS nos dois lados e não serve de medida.
#645/#646 (foco dos cartões de período segue a escolha, criador esconde barra e ajuda, capuz aberto, traje do ofício, caixa de marcar do tema; nada por quadro): 2026-12-22 (windows, pareado, 8 pares alternados, tolerância 3% na média e 5% no p1) contra `c05f2d16` (origin/main): Vila (150) vista da cidade média 222,6 → 220,9 FPS (-0,7%, 2/8 pares abaixo: sem regressão), p1 153,2 → 155,0 (+1,2%), draws 1516 → 1516, pior quadro 12,7 → 9,3 ms, piso ok.
#638/#632 (motor: quem chega ao posto entra no canteiro na chegada, `BuildingOccupancySystem` dentro da hora só para o lote de quem acordou; a Vila do menu decide na abertura; cliente só no reel): 2026-12-22 (windows, dentro da trava, 5 rodadas alternadas) contra `152e15dc`. Passo fino na Vila do menu (`WalkThroughHourReport.Cost`, Δ 50 ms, 08:10–12:10, 288 mil ticks, 150 NPCs, CPU do processo): semente 4242, main → ramo, 375/281/219/312/266 → 406/156/172/188/188 ms (mediana 281 → 188); semente 2 391/203/156/203/156 → 359/203/188/219/156 (mediana 203 → 203); despertares iguais (4841 e 5138). `FineTimeCostHarness` (1.000 NPCs, a hora da noite, 158 despertares) fica abaixo do relógio de 15,6 ms nos dois (0–31 ms por hora de mundo). Hora a hora (`compare-simulation-cost.sh`, 3 rodadas): 2,012 → 1,947 µs/NPC-tick (amostras 2,054/2,012/1,942 → 1,947/1,889/2,048), alocação 60.706 → 60.706 B/tick (razões 0,97 e 1,00).
#634 (um estado do relógio: faixa de pausa, degrau aceso, avisos do tempo): 2026-12-22 (windows, pareado, 8 pares alternados, tolerância 3% na média e 5% no p1, na trava `fps.lock`) contra `5e882da0` (origin/main): Vila (150) vista da cidade 222,3 → 222,2 FPS (−0,1%, 0/8 abaixo; p1 162,5 → 164,8, 3/8 abaixo), pior quadro 9,0 → 9,6 ms, draws 1516 → 1516; casa aberta `perf:5` 60,0 → 60,0 (p1 60,0 → 60,0, 0/8): sem regressão, pisos ok. Só eventos (abrir janela, leitura do tempo), nada por quadro.
#630 (o Entrar pela soleira aplica a pose da resposta: só na interação que muda prédio ou andar; nada por quadro): 2026-12-22 (windows, pareado, 8 pares alternados, tolerância 3% na média e 5% no p1) contra `5e882da0` (origin/main): Vila (150) vista da cidade média 218,8 → 224,2 FPS (+2,5%, 0/8 pares abaixo), p1 150,0 → 162,6 (1/8 abaixo), draws 1516 → 1516, pior quadro 10,6 → 9,7 ms; casa aberta `perf:5` 60,0 → 60,0 (0/8 abaixo), p1 60,0 → 60,0, draws 147 → 147. Sem regressão, piso ok.

- #637/#639/#640 (água de verdade: riacho e nascentes no lugar das poças; copa presa ao tronco e fora das casas; sem feixes de conversa longe): 2026-12-22 (windows, pareado, 8 pares alternados (+8 de confirmação no cenário com queda), tolerância 3% na média e 5% no p1) contra `c05f2d16` (origin/main): Vila (150) vista da cidade média 115,0 → 121,5 FPS (5,6%; sem regressao), p1 85,2 -> 90,6 (6,3%, 1/8 pares abaixo: sem regressao), draws 1381 → 1381, pior quadro 42,2 → 20,1 ms, piso ok; Praça da Cidade (400) às 17h, câmera de gente média 99,1 → 102,6 FPS (3,5%; sem regressao), p1 74,2 -> 74,2 (-0,1%, 3/8 pares abaixo: sem regressao), draws 233 → 234, pior quadro 48,6 → 33,1 ms, piso ok.
- #631/#658 (conversa com quem está ao lado e à vista; painel em coluna à direita; rótulo do andar sai com a conversa; fala responde primeiro): 2026-12-22 (windows, pareado, 8 pares alternados (+8 de confirmação no cenário com queda), tolerância 3% na média e 5% no p1) contra `1a755ca6` (origin/main): Vila (150) vista da cidade média 119,9 → 122,0 FPS (1,7%; sem regressao), p1 85,4 -> 84,8 (-0,7%, 8/16 pares abaixo: sem regressao), draws 1388 → 1388, pior quadro 26,0 → 31,9 ms, piso ok; casa aberta `perf:5` média 60,0 → 60,0 FPS (0,0%; sem regressao), p1 60,0 -> 60,0 (0,0%, 2/8 pares abaixo: sem regressao), draws 147 → 147, pior quadro 29,9 → 52,6 ms, piso ok.
- #636 (poste do lampião encostado na fachada, com índice por célula para o desvio dos corpos): 2026-12-22 (windows, pareado, 8 pares alternados (+8 de confirmação no cenário com queda), tolerância 3% na média e 5% no p1) contra `c0e1de54` (origin/main): Vila (150) vista da cidade média 245,6 → 244,8 FPS (-0,3%; sem regressao), p1 197,6 -> 190,6 (-3,5%, 2/8 pares abaixo: sem regressao), draws 1381 → 1381, pior quadro 9,2 → 9,2 ms, piso ok; casa aberta `perf:5` média 60,0 → 60,0 FPS (0,0%; sem regressao), p1 60,0 -> 60,0 (0,0%, 0/8 pares abaixo: sem regressao), draws 147 → 147, pior quadro 17,5 → 17,0 ms, piso ok.
- #650/#642 (cabelo cortado na linha do chapéu, sombra do alto da cabeça só do chapéu, balão de conversa, cartão sem o nome; malhas em cache, nada por quadro): 2026-12-22 (windows, na trava `fps.lock`, 8 pares alternados, tolerância 3% na média e 5% no p1) contra `c0e1de54`: Vila (150) vista da cidade 249,0 → 244,3 FPS (−1,9%, 2/8 abaixo; mediana pareada −1,4%), p1 230,0 → 220,0 (3/8 abaixo; mediana pareada 0,0%), draws 1388 → 1295; Praça da Cidade (400) às 17h 188,7 → 187,9 (−0,4%, 1/8 abaixo; mediana pareada −0,3%), p1 168,3 → 165,0 (4/8 abaixo; mediana pareada −5,4%, pares de −9,6% a +14,6%), draws 629 → 613; veredito do script: sem regressão. O p1 da praça não se firma: com as duas rodadas anteriores do ramo (cortes do cabelo um pouco diferentes), 24 pares dão mediana −1,0% e média +0,1% no p1, −0,3% e −0,6% no FPS.
- #673 (a ferramenta de quem trabalha não atravessa cerca nem parede; miolo de terra nas trilhas em bloco; conta na chegada e na troca de ação, nada por quadro): 2026-12-22 (windows, na trava `fps.lock`, 8 pares alternados, tolerância 3% na média e 5% no p1) contra `1ef3d78a`: Vila (150) vista da cidade 96,1 → 104,7 FPS (3/8 abaixo), p1 76,8 → 82,7 (3/8 abaixo), draws 1288 → 1288; Praça da Cidade (400) às 17h 87,8 → 87,6 (−0,2%, 2/8 abaixo), p1 68,4 → 68,8 (2/8 abaixo), draws 613 → 611; veredito do script: sem regressão. A máquina estava com a CPU a 100% por outros programas (a `main` fez ~96 FPS na Vila, contra ~245 nas medidas de antes) e na Vila quem rodou primeiro ganhou os 8 pares: o ganho da Vila é ruído, e a medida só exclui uma queda grande.
- #669 (enfeite de fachada e material do canteiro encostados na parede; a frente deles no índice do poste): 2026-12-22 (windows, na trava `fps.lock`, pareado, 8 pares alternados, tolerância 3% na média e 5% no p1) contra `d575fa58` (origin/main): casa aberta `perf:5` 60,0 → 60,0 FPS (travada em 60), p1 59,3 → 59,5, draws 147 → 147; Vila (150) vista da cidade em duas rodadas, porque a máquina oscilou na 1ª (de ~195 a ~105 FPS nos dois lados): 1ª 165,7 → 188,9 FPS (3/8 pares abaixo), p1 104,8 → 105,8 (3/8 abaixo), draws 1288 → 1288; 2ª, estável, 231,6 → 231,9 FPS (+0,2%, 0/8 abaixo), p1 157,9 → 150,2 (−4,9%, 5/8 abaixo, no limite), draws 1295 → 1295. Nos 16 pares, mediana pareada −0,3% no FPS e −4,6% no p1. O código da #669 não roda nessa cena: 0 consultas ao índice em 2.566 quadros medidos (mundo pausado); o ramo contra ele mesmo deu +7,1% no FPS e +12,4% no p1 em 8 pares. Veredito do script nas duas: sem regressão, piso ok. Multidão andando (praça) não medida.
- #546 (partida até o título): 2026-12-23 (linux, 4 núcleos, placa por SOFTWARE (llvmpipe), 1600×900, `scripts/client-open.sh`, 10 aberturas por caso, ms do processo ao título desenhado) contra `02e0c63`. **Alvo da época: mediana ≤ 2500 ociosa e ≤ 4000 com `test.sh` em paralelo** (o de hoje é a parte do jogo: [parte 4](desempenho-por-pr-4.md)). Ociosa: 3717/4040/3656/4163/3919/3390/3388/3734/3687/4201 → 2180/2348/2492/2032/1932/1783/1726/2138/1871/1616 (mediana 3725 → 1982). Carregada (carga 8–9): 5761/5637/5118/5775/4693/5616/5265/4566/4572/4794 → 3510/2841/3249/3351/2815/2926/2459/2667/2911/2725 (mediana 5191 → 2876). Projeto Godot vazio na mesma hora: ~570 ociosa, ~1000 carregada. Leitura do jogo em segundo plano: ~2 s, pior quadro 10,9 ms (headless).
- #794 (a medida de FPS pelo relógio): `perf`, `fps` e `stress` somavam o `get_process_delta_time()`, que o Godot corta em 133 ms: abaixo de 7,5 FPS tudo
  aparecia como 7,5, e o pior quadro e o p1 paravam em 133 ms. Agora medem o intervalo entre quadros no relógio (`Scenes/dev/frame_clock.gd`). Média acima de
  7,5 FPS segue comparável à dos registros antigos, menos no `stress`: ele contava a montagem da multidão (cortada em 133 ms) e tinha vsync; agora ela sai em
  `montagem_ms`, fora da média, e ele roda sem vsync. Pior quadro antigo perto de 133 ms é "133 ou mais". Todo passo novo que mede FPS usa o `FrameClock`.
- #828 (a casa medida por dentro): até aqui o cenário `house` do `client-stress.sh` media o **mapa do mundo** (o motor recusava a posse com o mundo
  pausado) e com vsync: os números "casa" dos registros acima não falam da casa. Agora a pessoa entra no corpo, a cena sai no log e o `perf` diz `dentro=<prédio>`.
  Placa por SOFTWARE (llvmpipe), 3 rodadas: 5,3/4,8/4,6 FPS, 858 a 865 draws, a mesma cena nas três. RTX 3050: ver [desempenho-por-pr-4.md](desempenho-por-pr-4.md).
- #691, #912, #1167 e #695 (fatia tempo e universos): 2026-12-25 (windows, RTX 3050, 1080p, sem vsync, 100 pessoas) contra 640a1ffa, 4 pares alternados: FPS parado no corpo 204,8 → 205,0, GPU 2,71 → 2,71 ms. O céu da
  colisão no auge, na rua, 5 pares: GPU 2,42 → 2,93 ms (+0,51; limite 0,8), FPS 301 → 278; sem colisão nada é desenhado. Preparo da passagem e chegada: 0 quadros acima de 100 ms (piores 79 e 41 ms).
#904, #926, #46 e #47 (fatia da tela: queda vista do chão, névoa baixa, criador com planta, peça levada no tamanho medido): 2026-12-24 (windows, RTX 3050, pareado, 4 pares calmos) contra `ea868158` (origin/main): stress:500 141,8 → 139,2 FPS (0/4 pares abaixo de -3%); Cidade 400 215,2 → 212,4 (1/4), p1 161,7 → 157,5 (1/4); peças levadas 86,8 → 87,2 (0/4); amanhecer na Vila de cima 216,9 → 212,4 (1/4) e na rua 317,2 → 310,1 (1/4); sem regressão. Névoa no «Vale da serra», com e sem, na placa: +0,35 ms de cima (4 pares), +0,21 ms na rua e +0,25 ms no fundo do vale (2 pares cada), com um lençol só.
