# As frases dos acontecimentos (#1465)

> A lista de acontecimentos conta **quem, o quê e onde**, como uma pessoa contaria. A frase é um dado, montada na API; o cliente só mostra.

## Onde mora cada coisa
| O quê | Onde |
|---|---|
| Uma frase por espécie de acontecimento (`WorldEventKind`) | `src/LivingWorld.Api/Visual/Events/sentences.json` |
| Preencher a frase com gente, casa, obra e cidade | `src/LivingWorld.Api/Visual/Events/` |
| O que o personagem do jogador sabe | `src/LivingWorld.Api/Players/PlayerNews.cs` |
| Juntar iguais, ordenar, hora em palavras | `client/godot/Scenes/event_story.gd` |
| A lista na tela, o filtro e os ícones | `client/godot/Scenes/event_timeline.gd`, `topic_icon.gd` |

## Espécie nova de acontecimento
Acrescente a linha dela em `sentences.json`. Sem isso o teste `EventSentencesTests` falha, e ele também recusa frase repetida, buraco,
código e «sem lugar». Campos de cada linha:

- `topic`: `familia`, `trabalho`, `crime`, `clima`, `poderes` ou `cidade` (o ícone, a cor e o filtro).
- `one` e `many`: a frase de um e a de vários (`{n}` = quantos).
- `small`: força ser (ou não ser) miudeza. Sem ele, decide o peso: abaixo de `smallBelow` é miudeza.
- `deed`: os campos de quem fez isto por vontade própria (`[0]`, `[0, 1]`); quando é o próprio jogador, não é notícia para ele. Com
  `deedWhen`, só quando um dos «campo=valor» valer (o cativeiro que acabou em fuga não foi ele que acabou).
- `young`: quem não pode ser menor de idade para a frase inteira valer; se for, vale a frase neutra, sem nome nem detalhe.
- `variants`: outra frase quando um campo do registro (ou a origem) tem certo valor. Muda de planta e filhote de bicho usam a mesma espécie
  do nascimento de gente (`Birth`): é a origem (`flora-lifecycle`, `fauna-lifecycle`) que os separa.

## A linguagem da frase
| Escreve-se | Vira |
|---|---|
| `{0}` | a pessoa do campo 0; sem ela, «alguém» |
| `{0~uma criança}` | a pessoa, ou o que vem depois do `~` se ninguém souber quem é |
| `{2&1}` | as duas pessoas, com « e » |
| `{0:filho\|filha}` | a palavra pelo sexo da pessoa (uma terceira vale quando não se sabe) |
| `{2=casa:x;*:y}` | o texto pelo valor do campo (`*` qualquer outro; `?` quem conta não sabe) |
| `{casa 0}`, `{oficina 1}`, `{recurso 2}`, `{oficio 1}`, `{obra 1}` | a família, a oficina, o recurso, o ofício e a obra pelo nome |
| `{onde}` | «em Cidade» |
| `[ … ]` | trecho que some inteiro se faltar qualquer parte dele: não se fala do lugar que não há |

## O que vai no canal
`events[].told` é opcional; cliente antigo ignora, servidor antigo não manda (o cliente cai no `label`). Leva `text`, `topic`, `weight`,
`group`, `many`, `small`, `count`, `people` e `source`. Miudezas iguais da mesma hora viajam numa linha só, com a conta em `count`; o resto
viaja um por um, e quem junta é a tela.

## Quem vê o quê
- **Quem observa** vê tudo, marcado «visão de administrador».
- **Quem conduz um corpo** pede `GET /players/{id}/diary?news=true`: só o que o personagem guarda na cabeça (`Psyche.Heard`, #144), na versão
  dele, que pode ter chegado trocada. Diz como soube («Você viu», «Ana contou para você»). Quem ele não conhece aparece por descrição («uma
  idosa»); a hora é a que ele acredita. Clicar só leva ao lugar se ele sabe onde foi.
- O que o motor não guarda na cabeça de ninguém (acontecimento sem gente) não aparece para quem joga: a tela não inventa.
- Crime só de registro (`recordOnly`) diz apenas «Um crime foi registrado», sem nome nem detalhe, e não chega ao personagem por aqui. O que é só registro mas não é crime (sair de casa, a gravidez, a criança) tem frase própria, também sem nomes.

## Ordem e peso
O peso vem da significância do fato no motor. Para o personagem soma a proximidade (`nearness`: ele mesmo, a família, conhecido). Na tela,
cada dia que passa tira um pouco do peso, para a notícia de hoje não ficar embaixo de uma velha.
