# Dar um poder a qualquer pessoa (#1368)

Quem conduz o mundo pode dar e tirar o poder de qualquer pessoa, em qualquer mundo, mesmo num que nasceu sem poder nenhum.
Na tela: ficha da pessoa, "Mais ▾", "Dar poder…" ou "Tirar poder…"; no menu de quem joga, "Ganhar ou perder um poder…"; e a
etapa opcional "Poderes" do criador de personagem.

## O catálogo
`GET /powers/catalog` junta, sem repetir id: os poderes do mundo aberto, os de todo pacote instalado e os modelos que o
jogador guardou no editor. A definição continua onde está; `scenarios/catalog/powers.json` só acrescenta o que ela não diz:

| Bloco | Para quê |
|---|---|
| `Powers` | nome, frase e origens possíveis de cada poder; sem isso valem o id e o `Source` |
| `Origins` | as origens: se é de nascença, se quem está perto vê, e o que a pessoa sente |
| `Reserves` | a reserva que vem junto quando o poder gasta mais do que a do corpo |
| `Words` | cada token em português; `""` esconde o que não interessa a quem joga |
| `Types` | os grupos da lista, em ordem, com nome e cor; o último recebe o que ninguém classificou |
| `Sorts` | de cada efeito: o tipo, o desenho e as palavras de quem procura ("correr", "voar") |
| `Seen`, `Lost` | o que sente quem viu e quem perdeu |

O tipo não se escreve em cada poder: sai do primeiro efeito dele que esteja em `Sorts` (num corpo passivo com formas, as formas).
Poder de pacote ou criado pelo jogador entra no grupo certo sozinho. A procura lê nome, frase, efeitos e essas palavras, sem acento.

## Só com o teclado
Setas na lista, Enter leva à origem e ao botão, Tab dá a volta na janela e Esc fecha; no controle, a seta sai da lista pelas
pontas. O foco não passa para o que está atrás. Conferido por teste automático, inclusive com botões de controle simulados; falta
experimentar com um controle de verdade.

## O que o mundo recebe
O recorte (`PowerParcel`): o poder, os que as formas dele dão, as fraquezas e o lugar delas, a reação das culturas e a
aparência. São blocos comuns de cenário, lidos pelos mesmos leitores.
- O que o mundo já define vence.
- Nada chega por herança a quem já vive: frequência e mutação zero, e as dos poderes antigos ficam como estavam.
- O lugar que enfraquece fica a `NearTownCells` células da primeira cidade, e não dá poder a quem passa por ele.
- Uma forma que se aprende com quem tem outra perde esse caminho se a outra não veio.

## Dar e tirar
- `POST /authoring/npcs/{id}/extraordinary/grant` com `powerId` e `origin`; `revoke` com `powerId`. Sem `origin` é o comando
  antigo do operador, só com poder que o mundo já tem.
- Só na própria máquina ou com o token de admin: num servidor que outra alcança, quem visita recebe 401 e não cria
  personagem com poder.
- É comando registrado (`GivePower`, `TakePower`), com o recorte dentro: o replay e o save não dependem do arquivo do pacote.
- O corpo, a idade, o custo e a fraqueza são os de sempre: o motor não sabe que o poder foi dado.
- É fato na vida da pessoa: `ExtraordinaryAcquired` com a origem e quem viu, memória e emoção. Só sabe quem viu, acordado e
  por perto, ou quem ouviu contar.
- Passa aos filhos só o poder que declara `Genetics`, e só se a origem é de nascença.
- A reserva que veio junto sai com o último poder que precisava dela. A de quem corre traz também reflexo e resistência à batida: no pacote,
  quem dá isso é outro poder da personagem. A toda, uma parede ainda mata.

## Custo
Num mundo sem poderes dados nada muda: nenhum campo novo é gravado, e o relógio faz uma pergunta por tique. Quando o
primeiro poder chega, os sistemas de poder entram no fim do relógio, na ordem em que estariam se o mundo tivesse nascido
com eles.

## Ver também
- [powers.md](powers.md) · [powers-realtime.md](powers-realtime.md) · [power-weakness.md](power-weakness.md)
- [packs.md](packs.md) — de onde vêm as definições
- [ADR-0092](../adr/ADR-0092-poder-chega-a-um-mundo-vivo.md) — por que o recorte vai no registro
