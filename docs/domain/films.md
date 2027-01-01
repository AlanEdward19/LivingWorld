# Filmes de abertura (`Presentation.films`)

O começo da vida de um personagem contado em imagem, com os bonecos e os efeitos do próprio jogo. É só dado: quem cria um
mundo ou um pacote pelo criador escreve o filme dele no mesmo bloco dos efeitos. O motor confere o formato e não lê mais
nada; nenhum filme entra no save nem muda a simulação.

## Quando passa
- Na primeira vez que se entra no mundo, antes de o tempo correr, na ordem de `order`. Cada filme passa uma vez por mundo.
- Pula com Espaço, Enter, Esc, o botão da tela ou A/B/Start do controle.
- «Reduzir clarões» tira o branco; sem tremor de tela, a câmera não treme.
- O filme no **pacote** do herói vai para todo mundo que use esse herói (a origem). O do **cenário** é só daquele mundo.

## Um filme
`id`, `title` (até 80 letras), `order` e `shots` (de 1 a 16 planos). Até 8 filmes por mundo.
`power` (id) passa o filme só para quem tem esse poder, e `people` (até 16 nomes) só para quem joga com um deles: num mundo de vários heróis, cada um vê a
sua origem. Sem os dois, passa para todos.

## Um plano
| Campo | O que faz |
|---|---|
| `seconds`, `text` | duração (1 a 30 s) e a legenda (até 160 letras) |
| `fade`, `flash`, `fog` | escurecer nas pontas, instante do clarão, névoa |
| `sky` | `top`, `low`, `stars`, `sun`, `sunSize`, `sunAt` |
| `light` | `color`, `energy`, `from`, `ambient` |
| `camera` | `from`→`to`, `look`→`lookTo`, `fov`, `shake` |
| `pieces` | até 60 peças |
| `people` | até 14 pessoas, com o corpo do jogo: `age`, `sex`, `pose`, `at`→`to`, `yaw`, cores, `cut`, `dress` |
| `fx` | até 12 efeitos de `Presentation.effects`, no segundo `t` |

## Uma peça
- `shape`: `box`, `sphere`, `cylinder`, `cone`, `capsule`, `ring`, `dome` ou `model` (um desenho pronto do jogo). `skin`: `plain`, `metal`, `planet`, `rock`,
  `windows`, `cloud`. `color` e `second` pintam.
- Anda de `at` a `to`, cresce de `size` a `grow`, gira `turn` graus por segundo.
- `glow` acende; `alpha`→`fadeTo` some; `crack`→`crackTo` abre rachaduras de fogo.
- `from`/`until`: o segundo em que aparece e some. `copies`: até 400 iguais espalhadas (`fly` as joga para fora).

## Onde mora
- Motor: `PresentationLoader.Films.cs` (faixas e recusas). Cliente: `Scenes/film/` (`film_book.gd` lê, `film_set.gd`
  monta o plano, `film_stage.gd` passa, `film_wire.gd` liga ao jogo).
- Exemplos: a queda do planeta em `packs/filho-do-poente/pack.json`, a infância em `periods/campina-do-poente.json`.
