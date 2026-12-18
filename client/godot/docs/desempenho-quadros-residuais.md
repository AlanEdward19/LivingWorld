# Cliente Godot: os quadros residuais da troca de vista e da entrada (#561, AD-399)

> Parte do [README](../README.md). Antes: [desempenho-troca-de-vista.md](desempenho-troca-de-vista.md) (#536). Método: [desempenho.md](desempenho.md).

**O que sobrava** depois da #536: na cidade, 1–3 quadros de 50–100 ms à vista por troca (1º prédio, 1ª pessoa, chão); na entrada do
mundo, quadros de 150–310 ms atrás da tela de entrada (a animação parava); no Sandbox, 520–670 ms à vista ao abrir a casa.

**Como foi medido.** `meter` com a fase de cada quadro lento (`processo`/`desenho`/`resto`, marcadas pelos sinais do quadro) e
sondas temporárias do `FrameCost`. Cada quadro lento tinha uma causa só:

| Causa | Onde aparecia | Custo |
|---|---|---|
| Ler a malha de volta da placa (`surface_get_arrays`, `append_from` do SurfaceTool) | lote do prédio (cada caixa de tamanho novo), figura de longe juntada, cabelo/nariz/mãos, animais | 1,6 ms por forma com a placa folgada; um quadro inteiro com vsync |
| Tipo de material novo (programa de desenho) | 1º prédio, 1ª pessoa, a casa por dentro, a cena nova | ~50 ms por tipo **mesmo com o cache de shaders no disco** (o 1º sem cache: ~270 ms) |
| O aquecimento da #536 soltava os seus bonecos | a 1ª pessoa da cidade compilava de novo | 25–36 ms |
| Montagem em blocos grandes | cena (`WorldView.new` 35–110 ms), interface (dois trechos sem rótulo de 100–160 ms), sons do retorno (~70 ms) | um quadro cada |
| Fatias somadas | prédios, pessoas e chão no mesmo quadro (8 + 6 + 8 ms e o que mais coubesse) | 50–60 ms |

A pista da #564 (o aquecimento nunca chamava `set_detail(true)`) era verdade, mas a perda maior era o boneco solto levar o programa junto.

**O que mudou** (só cliente; motor intocado, custo por NPC-tick igual).
- `render/mesh_arrays.gd`: vértices, normais e índices sem ler da placa. A malha montada por código guarda as listas nela (`register`);
  caixa e prisma saem do molde de tamanho 1 escalado (normal pela inversa transposta); cilindro, esfera e cápsula leem uma vez por forma.
  Usado no lote do prédio (`Merge._shape`), na figura de longe, em `NpcMesh.lathe/merged/swell_front`, nos adereços e nos animais.
- `render/prewarm.gd`: um item por quadro, e só em quadro folgado (`FrameCost.frame_usec` < 12 ms, no máximo 4 quadros de espera);
  um tipo de material por quadro (cor lisa, brilho, contorno de luz, sem luz, multidão, piso/azulejo/reboco/madeira da casa, veio e
  trama dos móveis, vidro, vapor, as duas placas de texto); o prédio real de exemplo; a pessoa vestida e vista de perto
  (`set_detail(true)`) e a de longe juntada. Os materiais ficam guardados na sessão (`Prewarm.kept`); só os nós somem.
- `world_view.gd`: `WorldView.new(true)` nasce vazia e `build_next()` monta uma camada por quadro (cada uma compila o seu material).
- `app_ui.gd`: a tela de entrada no seu quadro; a interface em mais trechos (HUD, moldura, modo comprar, retorno, janelas uma a uma).
- `feedback.gd`: os 15 sons gerados um por quadro e guardados na sessão (o som que falta ainda não toca).
- `frame_cost.gd`: `slice_ms(próprio)` = o que sobra de 16 ms depois das etapas já medidas no quadro (mínimo 1 ms): prédios,
  pessoas e chão dividem um teto por quadro.
- `buy_mode.gd`: os cartões da loja entram depois da subida da câmera (`rig.blending()`).
- `interior_view.gd`: `surface_material()` estático (o aquecimento compila o mesmo tipo); `npc_actor.gd`: só `_rim_material()` estático.

**Medida** (2026-12-18, Windows, RTX 3050, 1600×900, vsync desligado por `override.cfg` só da medida, mundo rodando, API própria por
preset; base = `origin/main` `70f04918`; pares base/ramo em sequência, só com a CPU abaixo de 55%). Pior quadro à vista (ms):

| Preset (API própria) | Tela de entrada (pior) | Entrar na cidade | Voltar ao mundo | Cidade de novo | 1ª pessoa de perto |
|---|---|---|---|---|---|
| Metrópole (400, seed 3) | 211 → 58 | 62 → 49 | 57 → 35 | 53 → 34 | 9 → 10 |
| Cidade média (seed 2) | 208 → 45 | 51 → 48 | 26 → 19 | 48 → 25 | 22 → 9 |
| Vila pequena (seed 11) | 255 → 52 | 45 → 43 | 6 → 7 | 54 → 26 | 25 → 17 |

Nenhum quadro à vista acima de 50 ms nas trocas, nos três presets (a base passa de 50 em 5 das 9 trocas). Sandbox: entrar
260 → 80 à vista (0 quadros > 100); modo comprar (B, guia fechado) 1º quadro 56 → 23–32, passo da câmera 0,42 → 0,08–0,10 m em 5 de 6 rodadas (0,13 numa com a máquina carregada; os
cartões da loja esperam a subida de 0,4 s acabar: montados no meio dela, cada fatia era um quadro de 20–40 ms); I/C 9–16 → 6–12.
Na 1ª medida da base, com a máquina mais carregada: entrar no mundo 286–312, Sandbox 674 à vista.

**FPS em regime** (`client-stress.sh --compare`): 5 pares contra a base: Vila 213,8 → 218,1; Cidade 214,0 →
216,0; praça 158,5 → 154,3 (−2,6%, dentro da tolerância); stress:500 e casa ~13 → ~13 (com vsync os dois lados presos a ~13 FPS na
máquina dividida; ver [desempenho-por-pr-3](desempenho-por-pr-3.md)). Os materiais guardados não desenham nada; nada roda em regime.

Testes: `test_residual_hitches_561.gd` (8; o arquivo não carrega sem a mudança): caixa e telhado iguais aos da placa; caixa nova e
peças do corpo sem leitura de volta; animal sem leitura; aquecimento com pessoa de perto, prédio e materiais guardados; `WorldView`
por camadas igual à de uma vez; sons um por quadro; `frame_usec` por quadro; fatias com teto comum. `test_buy_mode`: os
cartões esperam a câmera.
