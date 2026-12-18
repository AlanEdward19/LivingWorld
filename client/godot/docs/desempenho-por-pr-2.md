# Cliente Godot: medições de desempenho por entrega (2)

> Parte do [README](../README.md). Continuação de [desempenho-por-pr.md](desempenho-por-pr.md) (cheio, 100 linhas).
> Piso e método: [desempenho.md](desempenho.md).

## #527 (AD-372): a vista da cidade em poucas malhas

**O que era.** Cada janela, friso, degrau, poste, lâmpada e enfeite de prédio era um nó com malha e material próprios: 70 a 90
draw calls por prédio em cada passe (profundidade, cor e 4 cascatas de sombra); na metrópole de 400, 30 mil draw calls e 31 mil
objetos por quadro, ~100 ms de CPU de render. De longe, cada pessoa da multidão era tronco, cabeça e cabelo: 1.500 geometrias.

**O que mudou.**
- `building_mesh.gd`: as peças do prédio viram grupos (corpo, telhado, janelas, lâmpadas) com a cor no vértice e um material
  para a cidade inteira; vértices de cada forma guardados uma vez (caixa por tamanho, poste e lâmpada compartilhados).
- `building_batches.gd`: os prédios opacos de um quadrado de 16 × 16 células vão juntos num lote: `Solid` (corpo e telhado, com
  sombra), `Glass` (janelas acesas, apagadas e lâmpadas, sem sombra: vidro rente à parede) e uma fumaça (`GPUParticles3D` com
  emissão por pontos, 12 partículas por chaminé, como antes). Lote refeito aos poucos (3 ms por quadro).
- Quem precisa de translucidez própria (coberto pelo foco, raio-x, telhado aberto) sai do lote no mesmo quadro e é desenhado
  sozinho; a 3ª pessoa refaz o prédio peça a peça (`Detail`) só quando a linha câmera → corpo o cruza. Volta ao lote depois.
- `npc_far_merge.gd`: de longe, na multidão (> 150 pessoas, sem pose: AD-189), cada pessoa vira uma malha (mesmas peças e
  cores); voltar para perto desfaz no mesmo quadro. Peça com sombra, transparência, textura ou brilho fica fora.
- Nada visível sai: janelas acesas pelo motor (`lit`), fumaça das chaminés, cercas, placas, poste, porta, degrau, telhado.

**Medida** (2026-12-17, Windows, RTX 3050, 1600×900, sem vsync, mundo pausado, pares alternados `origin/main` (`434416f1`) ×
branch na mesma API e mesma sessão de máquina, CPU dividida com outros agentes a 100%). Passos: `city;wait:10;perf:8` (cidade
inteira) e `zoom:0.4;perf:6` (meia distância). FPS médio / p1 / draw calls:

| Mundo | Vista | Base | Branch |
|---|---|---|---|
| metrópole 400 (seed 3) | cidade | 7,5–12,0 / 6,7–7,5 / 30.656 | 88,2–181,8 / 64,7–102,9 / 882 |
| metrópole 400 | meia distância | 8,3–18,5 / 6,8–10,3 / 21.348 | 112,5–145,6 / 87,0–106,8 / 588 |
| cidade-média 150 (seed 2) | cidade | 13,2–22,1 / 11,9–12,9 / 13.621 | 156,4–194,8 / 96,0–110,0 / 1.521 |
| cidade-média 150 | meia distância | 28,0–38,1 / 20,1–25,4 / 8.474 | 193,3–225,5 / 135,0–150,0 / 969 |
| vila-pequena 40 (seed 11) | cidade | 37,6–48,9 / 26,9–31,5 / 4.135 | 161,5–223,8 / 120,9–172,4 / 498 |
| vila-pequena 40 | meia distância | 49,2–87,4 / 40,8–49,1 / 3.147 | 184,3–227,1 / 132,5–160,0 / 405 |

Objetos no quadro na metrópole 31.715 → 1.266; nós 22,4 mil → 9,2 mil; CPU de render 52–110 → 1,9–4,2 ms/quadro.
Entrar na cidade (`meter:enter-city`, 10 s): quadros > 100 ms 17–62 → 1–2 (o pior quadro, o 1º da cidade, 0,8–1,7 s, é igual
nos dois lados: é o da #536); vila-pequena 220–417 → 360–373 ms (ruído do mesmo quadro).
Metrópole com vsync (monitor de 60 Hz): 7,5–9,7 / p1 6,8–6,9 → 59,8–60,0 / p1 55,4–60,0. Com o mundo rodando (`resume`):
12,5–13,4 / p1 7,6–9,3 → 193,5–193,6 / p1 105,0–138,4.

`client-stress.sh --compare` (5 pares alternados, tolerância 3%, contra `4a1d4a74`): `stress:500` 57,5 → 57,2 FPS (−0,5%, pior quadro 144,9 → 141,9 ms); casa aberta `fps:5` 59,3 → 60,0 (pior quadro 120,2 → 61,0 ms): sem regressão. Depois da multidão nascer (`stress:500;perf:6`, sem vsync): 163,4 e 116,3 → 194,9 e 131,4 FPS.

Custo novo por quadro: `npc_far_merge` ~0,1 ms (revista de 2 pessoas por quadro; juntar a multidão leva ~30 quadros a 1 ms);
lote refeito só quando um prédio muda (3 ms por quadro no máximo). Motor sem mudança (sem custo por NPC-tick).
Testes: `test_city_batches.gd` (7) e `test_npc_far_merge.gd` (3) falham sem a mudança (contam geometrias desenhadas).
Diagnóstico novo nos `--steps`: `perf:S[,rótulo]` (média, p1, p5, pior quadro, draw calls, CPU/GPU de render), `drawstat`
(geometrias por camada, lotes), `layer:Nome=0|1` (esconde uma camada para medir o custo dela), `merge:0|1` (prédios peça a peça).

## #528 — gate de FPS na cena real (`client-stress.sh`)

Cenários: `stress:500`, Vila (150) e Cidade (400) do menu na vista da cidade, casa aberta. Piso que reprova: Cidade 90 FPS / p1 50,
Vila 60/60, casa 55/50, stress 50. RTX 3050 dividida com outros agentes; queda vista é confirmada com mais 5 pares.
- Ramo contra `3b468cb5` (main), 5 pares: Vila média 203,6 → 217,1 FPS, p1 105,6 → 120,0, 1.512 draws; Cidade 182,5 → 189,9 FPS,
  p1 108,0 → 108,2, 873 draws, pior quadro 18,7 → 13,2 ms; piso ok, sem regressão (exit 0). Casa 60/60 (vsync), 142 draws.
- Prova: cópia 10% mais lenta por quadro contra o ramo reprova Vila (média −23,4%, p1 −15,7%, 9/10 pares) e Cidade (−6,4%, p1 −14,8%,
  9/10); `merge:0` (otimização da #527 desligada) dá Cidade 28,3 FPS / p1 21,4 / 2.037 draws e o piso reprova (exit 1).
Custo: só cliente e só nos `--steps` (`perf` ganhou hitch50/100 e memória; `stress` imprime linha `perf[stress]`); motor sem mudança.

## #529 (AD-373): Criar e entrar no corpo
#529 (Criar e entrar: cortina até o corpo novo estar desenhado, cidade reassinada sob ela, 3ª pessoa que gira até caber atrás do corpo; nada por quadro fora da entrada): 2026-12-17 (windows, pareado, 5 pares alternados, tolerância 3%) contra `c7a1dfbf` (origin/main): stress:500 55,7 → 58,0 FPS (4,1%, pior quadro 149.7 → 144.6 ms; sem regressao); casa aberta `fps:5` 60,0 → 60,0 FPS (0,0%, pior quadro 26.5 → 17.6 ms; sem regressao). Entrada (Vila pequena, noite): médio 17,8 ms, pior 73,8 ms; andando 17,6 ms.

## #548 (AD-380): o snapshot baixa, lê e confere fora do quadro

**O que era.** O `/visual/subscribe` saía em pedaços de ~4 KB (`chunked`) e o `HTTPRequest` no fio principal lê um por quadro:
mundo da metrópole (4,1 MB) 13,2 s só de download, cidade dela (2,2 MB) 7 s, cidade média 3 s. Depois, no quadro da chegada,
a conferência do contrato (1,0–1,4 s no mundo da metrópole, 0,4–0,7 s na cidade dela) somava-se a aplicar e desenhar.
**O que mudou.** API com `Content-Length` (mesmo JSON); `HTTPRequest` em thread com bloco de 1 MB; UTF-8 + JSON e conferência
do contrato numa tarefa; a tela de carga diz "Recebendo o mundo… 1,2 de 4,1 MB" e "Lendo o mundo (4,1 MB)…" com a barra pelos bytes.

**Medida** (2026-12-18, Windows, RTX 3050, 1600×900, vsync, mundos pausados, API própria; 2 rodadas alternadas cliente+API da
`main` × branch; a 2ª rodada da base com os contratos, como no repositório). Tempo do pedido ao escopo desenhado / pior quadro
de download+leitura+conferência / pior quadro da carga inteira (inclui aplicar e desenhar, #536):

| Mundo | Escopo | Base | Branch |
|---|---|---|---|
| vila-pequena (377 KB / 211 KB) | mundo | 1,80–1,88 s / 33 / 215–225 ms | 0,67–0,72 s / 28–29 / 237–276 ms |
| vila-pequena | cidade | 0,98–1,17 s / 29 / 140–247 ms | 0,30 s / 25–33 / 143–163 ms |
| cidade-média (1,6 MB / 0,9 MB) | mundo | 5,98–6,48 s / 33–35 / 426–852 ms | 1,05–1,09 s / 23–28 / 456–488 ms |
| cidade-média | cidade | 3,24–3,77 s / 29–34 / 209–495 ms | 0,49–0,67 s / 29 / 205–296 ms |
| metrópole (4,1 MB / 2,2 MB) | mundo | 14,3–15,8 s / 35 / 894–2.323 ms | 2,36–2,59 s / 28–33 / 979–1.075 ms |
| metrópole | cidade | 7,45–8,23 s / 34 / 324–794 ms | 0,97–1,12 s / 27–35 / 348–395 ms |

Continuar → mundo da metrópole desenhado: 15,3–16,9 s → 2,8–3,5 s. Download: 13,2 s → 0,06–0,4 s; leitura 0,26 → 0,34–0,58 s
(agora inclui o UTF-8, em thread). Na metrópole depois de desenhada, 60 FPS (vsync) no mundo, na cidade e com o corpo criado
(`perf:5`, p1 60): os ~5 FPS da medida da #529 não se repetem. O quadro que sobra (~1 s no mundo da metrópole: `reload.terrain`
630 ms, `store` ~230 ms, `reload.ground` 130 ms) é aplicar e desenhar: #536.
`client-stress.sh --compare` (5 pares, 3%, contra `80a4d881`): `stress:500` 57,6 → 57,4 FPS (−0,3%, pior quadro 149,1 → 138,5 ms);
casa aberta `fps:5` 60,0 → 60,0 (pior quadro 30,0 → 24,2 ms): sem regressão. Motor sem mudança (sem custo por NPC-tick).
Testes: `test_snapshot_download.gd` (servidor local em pedaços e com Content-Length; conferência fora do quadro) e
`Subscribe_sends_the_whole_snapshot_with_its_content_length_and_the_same_json` falham sem a mudança.

## #552 (AD-381): Continuar no corpo
Continuar com personagem criado (`menu;resume;meter:x;wait:3;meter:continuar3s;wait:12;meter:ate15s;…;perf:5,depois`), 2 rodadas por
caso, antes = `origin/main`: `sem_figura` nos 3 s 77–84 → 0 (Vila pequena), 13–48 → 0 (Cidade média), 34–65 → 0 (metrópole), de
dia e de noite; `camera_corpo_1o` nenhum/11–50 m a 15 m de altura → 3,7–4,5 m atrás, 2,9–3,3 m de alto. `perf:5` depois da entrada:
60 FPS (p1 60) nos dois lados, salvo quando a multidão de longe não se junta (`npc_pose` ~150/quadro, 25–38 FPS, antes e depois).
Nada por quadro fora da entrada (`free_yaw` com 16 giros roda uma vez, sob a cortina). `client-stress.sh --compare` (5 pares, 3%,
contra `5313b078`): `stress:500` 53,6 → 53,4 FPS (−0,4%, pior quadro 140,1 → 143,4 ms); casa aberta `fps:5` 59,8 → 59,9 (pior
quadro 92,8 → 90,4 ms): sem regressão. Motor sem mudança. `test_resume_entry.gd` (3) falha sem a mudança.
