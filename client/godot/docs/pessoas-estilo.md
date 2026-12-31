# Cliente Godot: o estilo do corpo das pessoas (#1420)

> Parte de [pessoas.md](pessoas.md). **Vem desligado**: sem pedir, vale o corpo de sempre, com o molde e o material de sempre.

Um estilo é um arquivo em `people/styles/<id>.json`; nenhum código conhece um pelo nome.

| Campo | O que é |
|---|---|
| `mold` | O molde. `people_cut.mold` tem poucas faces e os mesmos traços do molde de sempre |
| `shader`, `paint` | O material e os números dele (`facet` faces planas, `wash` luz pintada, `edge` arestas, `strokes` pinceladas) |
| `size` | Multiplica as medidas de qualquer corpo: `head`, `hand`, `foot`, `limb`, `fore`, `wide` |
| `traits` | Quanto soma em cada traço de gente crescida (criança recebe menos; bebê, nada) |

- `talhado`: faces planas, cor lisa, proporção perto da de hoje.
- `pintado`: luz e pinceladas pintadas, arestas claras, cabeça, mãos e antebraços maiores.

Para ver: `godot --path client/godot -- --person-style=pintado`, ou `living_world/person_style` no projeto.

## O que não muda

Esqueleto, animações, pega das mãos, cores, corte da roupa e níveis de detalhe são os mesmos. Como cada ponto herda pesos e traços do molde de
sempre, idade, peso, músculo, gravidez, ferida, membro perdido, raça, cabelo e barba valem sem código novo.
O boneco da multidão distante e a primeira pessoa ainda são os de antes.

## Peça nova

Faça a peça como em [pessoas.md](pessoas.md) (`mold.py` ou `hair.py`) e corte a pasta bruta; o corte é automático:

```bash
python tools/people/cut.py <pasta> <cortada> [top_tunic,boots]   # JOBS=<processos>
godot --headless --path . -s res://tools/people/bake.gd -- <cortada> people/people_cut.mold
```

`cut.py` refaz tronco, manga, perna, braço e mão em anéis de poucos lados; o cabelo vira volume; o resto perde faces até a meta de `GOAL`.
Olhe a peça no estúdio antes de guardar (`"style"` em cada célula da folha). No jogo, a mesma cena em cada estilo:
`--steps "...;gente:estilos,<pasta>,<rótulo>,rua,fila,perto,conversa,passo,oficio,longe;quit"`.

Teste: `test_people_style_1420.gd`.
