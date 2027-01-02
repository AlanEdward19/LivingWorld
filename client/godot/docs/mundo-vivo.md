# Cliente Godot: luz, matéria, água, ar, vida e movimento (#1320)

> Parte do [README](../README.md). Medições: [desempenho-por-pr-4.md](desempenho-por-pr-4.md). O cliente só mostra: hora, tempo,
> vento, terreno, dano, corte e acerto vêm do motor. Sem o caso em cena, nada nasce e nada é calculado por quadro: `scene_looks.gd` lê
> o que muda devagar 10 vezes por segundo e só chama lente e chão todo quadro quando há algo em movimento.

## Níveis (Opções → Gráficos → Efeitos)

`Scenes/render/visual_levels.gd` é o ponto único: a tela de Opções lista dali, as preferências guardam dali e quem desenha pergunta
`Levels.of(chave)`; quem reage na hora usa `Levels.watch`. Passo de captura: `vfx:clouds=0,ssao=2`.

| Chave | O que é | Arquivo |
|---|---|---|
| `sky_light` | Céu HDR da hora e do tempo como luz ambiente e reflexo | `sky_light.gd` |
| `clouds` | Sombra macia das nuvens (#1091): até 26% no centro, anda com o vento, some à noite e com céu fechado; lida por vértice nos materiais do mundo | `cloud_shade.gd` |
| `bloom`, `grade` | Halo das luzes; curva de cor por hora, estação, tempo e lugar, com troca em 1,6 s | `sky_light.gd` |
| `ssao`, `penumbra` | Sombra de contato; sombra do sol que abre com a distância | `sky_light.gd`, `game_settings.gd` |
| `surface` | Ruído, relevo e aspereza de chão, parede, telhado, madeira, metal e tecido; molhado e neve. "Perto" só até uns metros da vista; "Alto" também longe | `material_detail.gd`, `solid_material.gd`, `surface_textures.gd` |
| `trees` | Copa com ramos, raiz e casca em relevo perto da vista (até 80 ou 300 árvores); depois delas (até 260 ou 900) os maços sem raminhos; a mata inteira numa malha só de 42 triângulos, com a sombra noutra de 24 | `tree_shapes.gd`, `near_trees.gd`, `bark_material.gd` |
| `water` | De fábrica ("Simples"), a água de antes, sem ler textura. "Média": onda comprida e miúda, fundo, espuma e a cor da margem na água rasa (~0,4 ms de placa com o rio à vista). "Alta": fundo torcido de verdade e espelho sobre todo o rio, com o chão cortado no nível da água | `water_renderer.gd`, `planar_mirror.gd` |
| `lamps`, `rays` | Lampiões que iluminam; feixes na janela e na mata, halo na neblina; no Volume, névoa que recebe luz | `street_lights.gd`, `light_shafts.gd`, `air_light.gd` |
| `cover`, `steps` | Capim, flor, folha caída, samambaia e arbusto em grupos; pedra e junco na margem (só no "Alto"); o que o vento leva; pegada, poeira e respingo pelo chão | `ground_cover.gd`, `drifting.gd`, `footprints.gd` |
| `shards`, `gaze` | Blocos do material no dano, no corte e no projétil; cabeça que acompanha quem passa | `shards.gd`, `gaze.gd` |
| `blur`, `focus` | Borrão só em velocidade extrema (segue a opção de conforto); quem corre com poder não tem o da lente: no "Completo" (não é o de fábrica) usa o da corrida; foco só na conversa | `lens.gd` |

Copa das árvores com luz por trás, vento e neve: `leaf_material.gd` (segue `surface`). Arco do projétil: `power/kinds/projectile.gd`.

## Regras que o código guarda

- **O chão plano recebe a mesma luz do horizonte.** `sky_light.level_gain` iguala o céu à cor única da ambiente; sem isso a borda do
  mapa vira uma linha.
- **De dia, ninguém some na sombra.** O rosto mais escuro fica entre 25 e 38 de 255 (medido em 6 rostos) (era 2 a 6): céu do dia a 0,7 com o sol a 0,72, o chão que
  devolve luz a quem está de pé (`sky_light.bounce`) e a curva que abre o quase preto (`OPEN_SHADE`), também com `grade` desligado. Nada olha
  a cor da pessoa, então madeira e vidro escuros abrem junto; num cômodo a abertura é menos da metade, e a noite não abre.
- **O lampião segue a luz do céu** (`street_lights.gloom`: hora, estação e nuvem), sobe aos poucos; são três, quem já está aceso tem a vez, e a troca apaga um antes de acender o outro.
- **O tempo é deste mundo**: ao sair, molhado, neve e mancha de nuvem zeram (`world_view`, `cloud_shade`).
- **A curva guarda o tom do meio de cada ponto** (`sky_light.bake`): a placa lê com meio ponto de folga, e sem isso a sombra toda escurece.
- **O material sai da cor e do tipo do motor**, e a camada de detalhe tem média neutra: a cor do prédio e do terreno não muda.
- **Detalhe miúdo some de longe** (mapas de nível e `fwidth`): nenhuma listra na vista de cima.
- **De fábrica, nada na rua lê a tela nem a profundidade**: um material só à vista já paga a cópia inteira. `test_water_1320.gd` percorre os materiais.
- **A fonte da praça e o poço não são beira de rio**: junco, pedra e capim ficam fora deles.
- **O terreno monta em outro fio** (`terrain_renderer.gd`): o que os dois fios usam passa por `shared_make.gd`, e o material nascido lá só entra na
  lista de `material_detail.gd` quando nenhuma montagem está em curso (`begin`, `finish`). Sem isso a memória se corrompia e o jogo fechava ao abrir o mundo.
- **Um anel fixo** guarda pegadas e blocos: o mais velho dá lugar ao novo; o movimento é todo no shader.
- **Nada é sorteado do mundo**: a variação é ruído pela posição e não volta ao motor.
- **Aquecimento**: cada programa novo passa por `prewarm_effects.gd` atrás da tela de entrada. Efeito novo entra ali.

## O que custa numa rua

Ali o limite é o processador: contam os desenhos e o script, não o efeito na placa. Com tudo desligado a rua empata com a main.

- **Capim em grupos**: cada 2×2 pedaços é um desenho (`ground_cover.gd`), e pedrinha, folha, samambaia, arbusto, junco e pedra são um cada.
- **Sombra da mata**: a copa que só faz sombra leva o tronco junto (`Shapes.shade`); o sol a desenha uma vez por fatia da sombra.
- **Capim por pedaço**: um prédio novo replanta só o pedaço de 12×12 em que ele está.
- **Poste que muda**: `lamps_moved` vale um quadro; é a única leitura da rua que não pode esperar a lenta.

A praça de medida é sempre a mesma cena (`dev/plaza_scene.gd`: 17h em ponto, a pessoa com mais gente em volta, empate pelo menor id)
e imprime tick, id e quantos há em volta; rodada com outro valor não conta.

## O que o motor ainda não diz

Corrimão, pedra solta com dano próprio e a matéria do projétil (flecha crava, bola ricocheteia) não existem no contrato. O projétil
chega onde o motor disse e solta lascas da cor dele; pedra grande não quebra. O que falta está em #1363.

## Fotos

Passos (`Scenes/dev/photo_steps.gd`), para a mesma cena em duas versões: `photosky:<hora>,<estação>,<clear|rain|fog|snow>` prende o
tempo do cliente e `photoeye:<lake|forest|hill|street|x;y>[,distância,altura,giro]` põe um olho de gente no lugar achado no terreno
(na rua, onde se vê mais gente). `photoeye:room[,<ordem>]` escolhe o canto de um cômodo mobiliado sem parede na frente; `look:lamps=1` acende os abajures só no
desenho. `photoeye:window` olha, de dentro da casa, a janela por onde o sol entra. `photohitch:start` e
`photohitch:<nome>` dizem o pior quadro de cada troca de cena.

Medidas de verdade (#214, `Scenes/dev/scale_probe.gd`): `scale:<json>[,<cidade>]` mede pessoas, prédios e móveis da cena, em metros;
`scaleshot:<png>,<prédio>[,<veículo>,<recuo>]` põe pessoa, porta e veículo lado a lado; `lensshot:<prefixo>,<still|walk|run|fast>,<s>[,<giro>]`
fotografa a câmera do jogo e diz lente, braço e quanto da tela o corpo ocupa. As faixas certas estão em `tests/test_real_sizes_214.gd`.
