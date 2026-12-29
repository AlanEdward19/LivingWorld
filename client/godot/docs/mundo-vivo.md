# Cliente Godot: luz, matéria, água, ar, vida e movimento (#1320)

> Parte do [README](../README.md). Medições: [desempenho-por-pr-4.md](desempenho-por-pr-4.md). O cliente só mostra: hora, tempo,
> vento, terreno, dano, corte e acerto vêm do motor. Sem o caso em cena, nada nasce e nada é calculado por quadro.

## Níveis (Opções → Gráficos → Efeitos)

`Scenes/render/visual_levels.gd` é o ponto único: a tela de Opções lista dali, as preferências guardam dali e quem desenha pergunta
`Levels.of(chave)`; quem reage na hora usa `Levels.watch`. Passo de captura: `vfx:clouds=0,ssao=2`.

| Chave | O que é | Arquivo |
|---|---|---|
| `sky_light` | Céu HDR da hora e do tempo como luz ambiente e reflexo | `sky_light.gd` |
| `clouds` | Sombra macia das nuvens (#1091): até 26% no centro, anda com o vento, some à noite e com céu fechado | `cloud_shade.gd` |
| `bloom`, `grade` | Halo das luzes; curva de cor por hora, estação, tempo e lugar, com troca em 1,6 s | `sky_light.gd` |
| `ssao`, `penumbra` | Sombra de contato; sombra do sol que abre com a distância | `sky_light.gd`, `game_settings.gd` |
| `surface` | Ruído, relevo e aspereza de chão, parede, telhado, madeira, metal e tecido; molhado e neve | `material_detail.gd`, `solid_material.gd`, `surface_textures.gd` |
| `trees` | Copa com ramos, raiz e casca em relevo perto da vista (150 ou 360 árvores); as ~300 seguintes com os maços sem raminhos; a mata inteira numa malha só de 42 triângulos | `tree_shapes.gd`, `near_trees.gd`, `bark_material.gd` |
| `water` | Refração, cor pela profundidade, espuma; no Alto, fundo torcido de verdade e espelho sobre todo o rio, com o chão cortado no nível da água | `water_renderer.gd`, `planar_mirror.gd` |
| `lamps`, `rays` | Lampiões que iluminam; feixes na janela e na mata, halo na neblina; no Volume, névoa que recebe luz | `street_lights.gd`, `light_shafts.gd`, `air_light.gd` |
| `cover`, `steps` | Capim, flor, folha caída, samambaia e arbusto em grupos; pedra e junco na margem; o que o vento leva; pegada, poeira e respingo pelo chão | `ground_cover.gd`, `drifting.gd`, `footprints.gd` |
| `shards`, `gaze` | Blocos do material no dano, no corte e no projétil; cabeça que acompanha quem passa | `shards.gd`, `gaze.gd` |
| `blur`, `focus` | Borrão só em velocidade extrema (segue a opção de conforto); foco só na conversa | `lens.gd` |

Copa das árvores com luz por trás, vento e neve: `leaf_material.gd` (segue `surface`). Arco do projétil: `power/kinds/projectile.gd`.

## Regras que o código guarda

- **O chão plano recebe a mesma luz do horizonte.** `sky_light.level_gain` iguala o céu à cor única da ambiente; sem isso a borda do
  mapa vira uma linha.
- **O material sai da cor e do tipo do motor**, e a camada de detalhe tem média neutra: a cor do prédio e do terreno não muda.
- **Detalhe miúdo some de longe** (mapas de nível e `fwidth`): nenhuma listra na vista de cima.
- **Um anel fixo** guarda pegadas e blocos: o mais velho dá lugar ao novo; o movimento é todo no shader.
- **Nada é sorteado do mundo**: a variação é ruído pela posição e não volta ao motor.
- **Aquecimento**: cada programa novo passa por `prewarm_effects.gd` atrás da tela de entrada. Efeito novo entra ali.

## O que o motor ainda não diz

Corrimão, pedra solta com dano próprio e a matéria do projétil (flecha crava, bola ricocheteia) não existem no contrato. O projétil
chega onde o motor disse e solta lascas da cor dele; pedra grande não quebra.

## Fotos

Passos (`Scenes/dev/photo_steps.gd`), para a mesma cena em duas versões: `photosky:<hora>,<estação>,<clear|rain|fog|snow>` prende o
tempo do cliente e `photoeye:<lake|forest|hill|street|x;y>[,distância,altura,giro]` põe um olho de gente no lugar achado no terreno
(na rua, onde se vê mais gente). `photoeye:room[,<ordem>]` escolhe o canto de um cômodo mobiliado sem parede na frente; `look:lamps=1` acende os abajures só no
desenho. `photoeye:window` olha, de dentro da casa, a janela por onde o sol entra. `photohitch:start` e
`photohitch:<nome>` dizem o pior quadro de cada troca de cena.
