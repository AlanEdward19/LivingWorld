# Cliente Godot: o corpo das pessoas

> Parte do [README](../README.md). Issue #1188, PR #1347. Números em [desempenho-por-pr-4.md](desempenho-por-pr-4.md).

O corpo que se vê é uma malha só por pessoa, somada por código a partir de um molde comum: proporções, idade, rosto, cabelo, barba, roupa,
ferida e membro perdido são deslocamentos dos mesmos vértices. Nada é sorteado aqui: tudo sai do que o motor manda e da semente da pessoa.
Raça é proporção no dado (`spec`), nunca um nome no código.

## Quem faz o quê (`Scenes/people/`)

| Arquivo | Papel |
|---|---|
| `person_from_npc.gd` | Lê o `NpcActor` e devolve os dados da pessoa |
| `person_form.gd` | Dos dados aos traços do molde, tamanhos e cores |
| `person_mold.gd` | O molde em memória, com trava; sai dela depois de 3 s sem uso |
| `person_mesh.gd` | Soma os traços e corta a roupa: a malha pronta, fora da linha principal |
| `person_rig.gd`, `person_poses.gd` | Os ossos e as poses |
| `person_figure.gd` | A malha na cena, as cores e os apoios (`person_aids.gd`) |
| `skin_light.gd` | A luz do céu na pele muito escura |
| `person_skin.gd` | A ponte com o jogo: quando refazer, com que detalhe, que pose copiar |

O boneco antigo continua por baixo: a pose é calculada nele e copiada em `follow()`. Ele desenha a multidão distante e a primeira pessoa.
`stands()` diz qual dos dois se desenha; nunca os dois. Só quem corre borrado fica sem nenhum: dele se vê o rastro.

## Os braços de quem anda (#1419)

- `npc_rig.gd` balança cada braço como um pêndulo (`arm_wave`), contra a perna do mesmo lado; o cotovelo dobra para a frente. O passo curto balança menos, e
  cada pessoa tem o seu jeito, tirado do id (`own_swing`).
- `free_arm` diz quanto o braço é só do passo. Gesto, golpe, peça ou colo o tomam aos poucos; só com ele solto `person_skin.gd` prende o cotovelo para trás.
- Quem leva ferramenta de uma mão balança a outra. Junto do móvel a mão do jogador para antes dele, como o pé.
- Teste: `test_walk_arms_1419.gd` mede giro e tranco por quadro, fechamento do ciclo e simetria.

## O que segura o custo

- **Detalhe**: quatro malhas pelo tamanho na tela (`SIZES`). A cheia fica com duas pessoas por vez (`CLOSEST`) e com o jogador e o selecionado.
- **Vaga da cheia**: quem vai para longe, bolha ou primeira pessoa a larga na hora; quem sai da tela, quando outro a pede.
- **Montagem**: uma pessoa por vez no jogo inteiro, em linha de trabalho; a maior na tela primeiro. Até lá fica a malha de antes.
- **Salto da câmera** (#1399): perto (15 m) e ainda sem corpo, até três montagens de uma vez (`LINES`), a maior e mais ao centro primeiro, uma
  vestida por quadro. Enquanto isso o boneco não se mostra: a pessoa surge com o corpo em até 0,3 s (`SHY_MS`), ou o boneco volta. O jogador e o escolhido nunca somem.
- **Pele escura** (#1398): `skin_light.gd` leva ao material a luz ambiente do lugar, e a pele mais escura devolve um pouco mais dela. No breu, nada.
- **Só cor** (sujeira, desgaste, palidez) não refaz a malha.
- **Pose**: `pace()` e `PoseLod`. O jogador, o selecionado e o corpo solto posam em todo quadro.
- **Corredor**: quem passa de 9 m/s de mundo também, até seis (os maiores na tela); o resto volta à fila, no mesmo teto por quadro.
- **Primeira vez**: `render/prewarm.gd` prepara o corpo atrás do aviso de carregamento.

## Refazer o molde

O jogo só lê `people/people.mold` e as texturas de `people/`. Refaça quando mudar um traço, uma peça de roupa, um corte ou uma barba.
Precisa de Python com numpy e Pillow. Rode de `client/godot`, com uma pasta de trabalho fora do repositório:

```bash
python tools/people/mold.py <pasta>            # corpo, cabeça e roupa; escreve index.json
python tools/people/hair.py <pasta>            # cabelo, barba e chapéu; entra no mesmo index.json
godot --headless --path . -s res://tools/people/bake.gd -- <pasta> <pasta>/people.mold
python tools/people/textures.py <pasta>        # só se mudou a pintura
```

- `mold.py` vem primeiro: sem lista de peças ele refaz o `index.json` inteiro. Um segundo argumento (`top_tunic,boots`) refaz só essas.
- `bake.gd` faz os níveis de detalhe. `KEEP`, `POINTS` e `BENDS` dizem quantos triângulos sobram; `thin.gd` mede o erro com o corpo dobrado.
- Copie o resultado para `people/` só depois de olhar as folhas do estúdio:

```bash
python tools/people/cast.py <pasta>/folhas.json
godot --path . -s res://tools/people/studio.gd -- <pasta>/folhas.json <pasta>
```

## Ao mexer

- Outro estilo de corpo (desligado de fábrica): [pessoas-estilo.md](pessoas-estilo.md).
- Testes: `bash scripts/client-test.sh --filter people`.
- Traço novo entra em `head.py` ou `body.py`, no molde e em `person_form.gd`.
- Aparência nova não pode custar quadro nem memória de vídeo: meça como em [desempenho.md](desempenho.md).
