# Cliente Godot: a multidão de perto (#564, AD-394)

> Parte do [README](../README.md). Piso e método: [desempenho.md](desempenho.md). Fusão de longe: [desempenho-por-pr-2.md](desempenho-por-pr-2.md) (#527).

## O que era

Medido na #552: depois de entrar no corpo perto de onde a multidão se junta, 25 a 38 FPS. O gargalo era CPU do processo
(`npc_pose`/`npcs` 35 a 50 ms por quadro), não a GPU. Duas regras de antes, as duas presas a números da cidade e não ao que se vê:

- **"Multidão" = mais de 150 pessoas.** Na vila de até 150, todo mundo dentro do raio da vista (`zoom × 1,5`) era posado TODO
  quadro, inclusive quem estava atrás da câmera: ~150 poses por quadro (26.400 em 176 quadros num beco sem ninguém na tela).
- **A figura de longe pelo zoom da isométrica.** Na 3ª pessoa o zoom da isométrica continuava valendo: com mais de 150 pessoas e o
  zoom > 16, quem estava colado no corpo virava tronco sem braços nem pernas (rápido, mas errado); com o zoom ≤ 16, todos posavam.

## O que mudou (`Scenes/render/pose_lod.gd`, `npc_renderer.gd`)

Por quadro, a câmera de verdade (perspectiva ou ortogonal) diz quanto da altura da tela cada pessoa ocupa:

| Na tela | Pose |
|---|---|
| fora da tela (com margem do braço e do giro da câmera) | nenhuma; só anda |
| ≥ 9% da altura (~100 px em 1080p; ~14 m na 3ª pessoa) | completa, **todo quadro** (também o corpo do jogador, o selecionado e quem tem esqueleto) |
| 4,5 a 9% | a cada 2 quadros |
| 2,2 a 4,5% | a cada 3 |
| < 2,2% | a cada 4; parado, o dobro (a respiração é lenta) |
| < 0,8% (~9 px) | nenhuma |

O tempo pulado se acumula: o passo não muda, só a frequência com que a pose é refeita (como na AD-189). Quem não está perto entra
numa fila com **teto de 24 poses por quadro** (`PoseLod.BUDGET`); a fila gira, quem ficou de fora num quadro entra no seguinte.

Na vista de gente, numa multidão (> 150), a figura de longe é **por pessoa**: abaixo de 3,5% da tela (~35 m) vira tronco e cabeça,
juntada na malha da #527; volta a ter braços e pernas acima de 4,5% (histerese), e a malha juntada some no mesmo quadro. Fora da tela
ninguém troca de nível (girar a câmera não refaz a multidão de uma vez). Na isométrica a figura de longe segue o zoom, como antes.
O desvio de quem anda (AD-197r) volta a rodar na 3ª pessoa com o zoom da isométrica longe.

## Cenário `praca` (`client-stress.sh`)

A Cidade (400) avançada 8 h de mundo (17h; o passo do admin, a mesma cena em toda rodada) e depois andando a 1x (pausado ninguém
caminha e a pose parada sai barata), câmera de gente (3ª pessoa, sem encarnar) em quem tem mais gente desenhada a menos de 20 m
(`praca:20,30`: chegou da isométrica com zoom 30; 35 pessoas). Piso: média ≥ 60, p1 ≥ 45.

## Medida

Windows, máquina dividida com outros agentes; pares alternados `main`/branch na mesma API, praça às 17h, mundo a 1x,
8 s de `perf` sem vsync. Mediana dos pares; `npc_pose` é o custo de script da pose (FrameCost).

| Cena | `main` | branch |
|---|---|---|
| Cidade média (150), praça, 4 pares: média / p1 / p5 | 132,6 / 97 / 112 FPS | 227,6 / 180 / 199,9 FPS |
| idem: pior quadro | 11,6 a 28,0 ms | 6,3 a 8,0 ms |
| idem: poses por quadro / `npc_pose` por quadro | 116 / 2,8 ms | 9,9 / 0,51 ms |
| Cidade (400), praça, 2 pares: média / p1 | 208 / 138 FPS | 160 / 110 FPS |
| idem: draws / `npc_pose` por quadro | 340 / 0,05 ms | 597 / 2,1 ms |
| `client-stress.sh --only praca` (3 rodadas, só a branch) | — | 167,1 / p1 120,2 / p5 143,1; pior 12,6 ms (piso ok) |

Na cidade de 400 a `main` é mais rápida porque está errada: na 3ª pessoa todo mundo (até quem está colado no corpo) é tronco e
cabeça sem braços nem pernas. Na branch quem está perto tem corpo inteiro e anda todo quadro (+257 draws, ~1,4 ms por quadro), e o
piso da praça sobra (160 FPS). Ponto fraco: numa janela com a máquina carregada por outro agente, a branch caiu a 71 a 80 FPS
(p1 34 a 55) enquanto a `main` ficou em 125 a 210; o corpo inteiro perto custa CPU, e a CPU disputada pesa mais nele. Refeito
com a máquina livre: 158 a 162. Capturas antes/depois: passo `shot:` antes do `perf`.

Sem regressão nos cenários de antes (`client-stress.sh --compare`, 5 pares alternados com a `main`, máquina carregada): `stress:500`
58,4 → 58,5 FPS (p1 39,7 → 56,8); casa 60,0 → 60,0; Vila (150) 89,2 → 88,6 (p1 60,7 → 65,8; sem regressão); Cidade (400)
82,6 → 86,4 (p1 58,0 → 61,6). O piso de 90 da Cidade furou nos dois braços pela carga da máquina, não pela mudança. Na mesma
rodada carregada a praça fez 73,3 FPS, p1 54,0 (piso ok).

## Quem está parado não paga pelo véu do pulo (#1129)

A 1 h de mundo por segundo (o mundo sem jogador) o véu do #782 fica ligado o tempo todo, e cada boneco passava pela conta do pulo a
cada quadro. Contado na vila de 150 pessoas (1109 quadros): 0,73 ms por quadro iam para os ~130 parados (5,6 µs cada), 0,22 ms para os
~20 que sumiam, estavam fora do desenho ou voltavam, e desses 0,04 ms eram a troca de `transparency`. Agora quem está parado e
assentado no plano não refaz conta nem reescreve a transformação (`NpcActor._calm`), a rota acabada não é recalculada
(`RouteWalk.done_at`) e o esmaecer troca as peças em 8 degraus. Na margem do rio o chão segue medido todo quadro.

Contra a `f1a34b08`, pares alternados, 8 s sem limite de quadros, RTX 3050 (razão da mediana; 1,00 = igual). O "antes" é a `main`
978a5a100, da mesma tarde; a `main` de onde o conserto saiu (6bd6b7fdb) não foi medida sozinha:

| Cena | Passe `npcs` antes | depois | FPS médio antes | depois |
|---|---|---|---|---|
| Vila a 1 h/s (6 e 4 pares) | 1,92 | 1,30 | 0,779 | 0,913 |
| Vila, 12h30 (6 e 3 pares) | 1,30 | 1,15 | 0,895 | 0,917 |
| Rua da metrópole, 17 h (3 e 3 pares) | 1,77 | 1,24 | 1,036 | 1,168 |

O que ainda falta na vila (0,45 ms por quadro): 0,17 no passe `npcs`, ~0,2 na CPU do desenho e o resto sem dono.
