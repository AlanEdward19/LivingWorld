# Marca e introdução (#1374, #1135)

**A logo**: portas uma dentro da outra (universo, cidade, casa, pessoa). O dono do desenho é `icon/icon.svg` (48 px para cima) e
`icon/icon_small.svg` (16 a 32 px); `icon/logo.svg` é a versão com o nome, do título. Copiadas para o site e o README em
`site/static/icon.svg` e `docs/media/logo-{light,dark}.svg`.

**Trocar por outra proposta** (prancha em `docs/media/brand/logo-board.webp`, vetores ao lado):

1. Copie `option-X.svg` sobre `icon/icon.svg` e `site/static/icon.svg`, e `option-X-small.svg` sobre `icon/icon_small.svg`.
2. `bash scripts/make-icon.sh` refaz o `.ico`, o `.icns` e a imagem da partida.
3. Troque o símbolo nas três versões com o nome e a figura final da introdução (`Scenes/intro/intro_pen.gd`).
4. Ajuste em `tests/test_app_icon.gd` as cores que se contam em 16 px.

**A introdução** (`Scenes/intro/`): do espaço ao planeta, à cidade em quatro épocas com um poder em cada, à porta de uma casa e à logo.

- `intro.gd`: abre por cima do menu já montado, então a partida não espera. Tecla, clique, toque ou botão do controle pula, e o
  aperto não chega ao menu. Inteira (18,6 s) na primeira vez; depois, 4 s. A lembrança fica em `intro.cfg`, ao lado de `settings.cfg`:
  apague o arquivo para rever a inteira. Não abre com `--steps` nem sem janela.
- `intro_film.gd`: o tempo de cada cena e as legendas. `intro_skyline.gd`: a tabela `AGES`, uma linha por época.
- `intro_pen.gd`: as formas da logo por código. A porta da casa e a da logo são a mesma, por isso a troca não se vê.
- Música própria: `intro` em `tools/make_audio_music.gd`; `bash scripts/make-audio.sh intro` a refaz. Usa o volume da música.
- Conferir sem assistir: `tools/intro_shots.gd` fotografa os instantes pedidos.
