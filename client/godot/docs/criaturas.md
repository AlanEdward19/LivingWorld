# Criatura: o corpo inteiro de uma forma (#1370)

`Presentation.forms[].creature` troca a pessoa por outro corpo enquanto a forma dura. É só dado: pacote, cenário ou criador.
Exemplos prontos: as dez formas de `scenarios/packs/doze-vidas/pack.json`. Medidas em metros; x para a esquerda do corpo, y para cima, z para a frente.

| Campo | O que é |
|---|---|
| `skin` | `hide`, `scales`, `rock`, `slime`, `bark`, `crystal`, `ember`, `shell`, `void`, `circuit` |
| `gait` | `two` (de pé), `four` (de quatro), `none` (não dá passos) |
| `hover` | a que altura paira, 0 a 2 |
| `colors` | 1 a 6 cores: `"33aa55"` ou `{"color": "33aa55", "glow": 2}` (brilho 0 a 4) |
| `joints` | juntas com a posição `[x, y, z]`; `hip` é obrigatória |
| `bones` | até 40 ossos a mais: rabo, asa, braço extra |
| `flesh` | 1 a 80 massas que se fundem na malha |
| `parts` | até 40 peças duras: olho, chifre, asa |

**Juntas.** No meio: `hip`, `chest`, `neck`, `head`, `jaw`, `eyes`. Dos dois lados, escritas uma vez só: `arm`, `elbow`, `hand`, `leg`, `knee`, `foot`.

**Osso.** `id`, `on` (a junta ou o osso que o segura, já declarado), `at`, `move`, `swing` (graus), `rate` (vezes por segundo), `mirror`.
`move`: `sway` balança, `flap` bate, `still` fica parado, `copy` repete o osso de `of` (o segundo par de braços). Preso a algo que existe dos
dois lados, precisa de `"mirror": true`.

**Massa.** `on`, `from`, `to`, `r` (um raio ou dois), `flat` (achata por eixo), `color` (o número da cor na lista), `mirror`.

**Peça.** `on`, `shape` (`eye`, `horn`, `crystal`, `wing`, `petal`, `sphere`, `box`, `ring`, `cylinder`, `blade`), `at`, `size`, `rot` (graus), `bend`, `color`, `mirror`.

O motor confere tudo ao carregar e diz o campo errado. Folha de conferência das formas: `res://tools/creature_sheet.tscn`.

Código: `Scenes/power/creature_mesh.gd` (a malha, feita fora do quadro uma vez por forma) e `Scenes/power/creature_body.gd` (a pose).
