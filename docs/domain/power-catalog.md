# Dar um poder a qualquer pessoa (#1368)

Quem conduz o mundo pode dar e tirar o poder de qualquer pessoa, em qualquer mundo, mesmo num que nasceu sem poder nenhum.
Na tela: ficha da pessoa, "Mais ▾", "Dar poder…" ou "Tirar poder…"; no menu de quem joga, "Ganhar ou perder um poder…"; e a
etapa opcional "Poderes" do criador de personagem.

## O catálogo
`GET /powers/catalog` junta, sem repetir id: os poderes do mundo aberto, os de todo pacote instalado e os modelos que o
jogador guardou no editor. A definição continua onde está; `scenarios/catalog/powers.json` só acrescenta o que ela não diz:

| Bloco | Para quê |
|---|---|
| `Powers` | nome, frase e origens possíveis de cada poder; sem isso valem o id e o `Source`. `SameAs`: faz quase o mesmo que outro, e só o outro é oferecido |
| `Origins` | as origens: se é de nascença, se quem está perto vê, e o que a pessoa sente |
| `Reserves` | o que vem junto: o corpo que aguenta um efeito (`Effect` acima de `Above`), o fôlego da corrida que não traz o seu, e a reserva quando a energia não paga |
| `Words` | cada token em português; `""` esconde o que não interessa a quem joga |
| `Types` | os grupos da lista, em ordem, com nome e cor; o último recebe o que ninguém classificou |
| `Sorts` | de cada efeito: o tipo, o desenho, as palavras de quem procura ("correr", "voar") e o verbo |
| `Facts` | de cada efeito: que números mostrar ("Alcance", "Dano"); o valor sai da definição do poder, nunca do texto |
| `Lacks` | o que falta a quem não pode pagar: "energia insuficiente para voar" |
| `Seen`, `Lost` | o que sente quem viu e quem perdeu |

O tipo não se escreve em cada poder: sai do primeiro efeito dele que esteja em `Sorts` (num corpo passivo com formas, as formas).
Poder de pacote ou criado pelo jogador entra no grupo certo sozinho. A procura lê nome, frase, efeitos e essas palavras, sem acento.

## Só com o teclado
Setas na lista, Enter, Espaço ou A marcam (vários de uma vez; no mouse, a caixa ou dois cliques), a seta da direita leva à origem e ao botão, Tab dá a volta na janela e Esc fecha; no controle, a seta sai da lista pelas
pontas, A confirma e B fecha. O foco não passa para o que está atrás. Conferido por teste automático, inclusive com botões de controle simulados; falta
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
- O que vem junto (`PowerCompany`) depende só do conjunto de poderes, nunca da ordem: quem corre rápido tem reflexo e resistência à
  batida, e o fôlego da corrida (`Breath`), que só ela gasta e que volta sozinho; quem gasta mais do que tem ganha uma reserva, maior se o poder for mais caro. A toda, uma parede ainda mata.
- É refeito ao dar, tirar, perder por qualquer caminho (o objeto furtado) e chegar de outro universo. Só o que foi dado pede algo;
  o que a pessoa já tinha, de nascença ou de objeto, ajuda e não muda. Tirar e dar de novo não enche a reserva.
- Num mundo salvo antes do fôlego, a corrida já dada continua a gastar a energia que gastava: o que o mundo define vence.
- Quem atravessa leva o poder dado, com o recorte dele na cápsula, também para o passado e para onde ninguém o conhece. O poder que
  é das leis de um mundo fica nele, e a resposta da travessia diz qual ("o poder (…)").
- Tudo é conferido antes de mudar o mundo, também a aparência. Quem cria personagem escolhe até 12 poderes, sem repetir.
- Tirar no meio do uso segue a regra: sai da forma, cai do voo, e quem viajava a toda freia.
- Um poder com defeito num pacote fica de fora da lista, com o motivo na tela (`skipped`); os outros seguem.

## Custo
Num mundo sem poderes dados nada muda: nenhum campo novo é gravado, e o relógio faz uma pergunta por tique. Quando o
primeiro poder chega, os sistemas de poder entram no fim do relógio, na ordem em que estariam se o mundo tivesse nascido
com eles.

## Ver também
- [powers.md](powers.md) · [powers-realtime.md](powers-realtime.md) · [power-weakness.md](power-weakness.md)
- [packs.md](packs.md) — de onde vêm as definições
- [ADR-0092](../adr/ADR-0092-poder-chega-a-um-mundo-vivo.md) — por que o recorte vai no registro
