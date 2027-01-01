# Modo construção: a casa inteira (#1365)

Continua [buy-and-build.md](buy-and-build.md) (loja, móvel, parede, porta, ampliar, pintar). Aqui: janela, telhado, andar, cômodo pronto, parede em linha,
tipo do cômodo, desfazer, a conta do dinheiro e o que ainda falta para morar. O motor valida, cobra e aplica; o cliente pergunta, mostra e pede.

## Os dados (`Home.build`, `scenarios/catalog/home-build.json`)
- `window` `{price, close, beauty}` · `storey` (moedas por célula do andar novo), `maxStoreys`, `storeyKind` (o tipo do cômodo que nasce lá em cima).
- `roofs[]` `{id, name, form, color, price, beauty}`: `form` é um perfil de `house_forms.gd` (forma desconhecida muda só a cor); o preço é por célula do térreo.
- `rooms[]` `{id, name, kind, width, depth, floor?, wall?}`: o cômodo pronto, com a tinta do piso e da parede (`Home.paints`).
- `essentials[]` `{id, name, objects, perResidents?, sleeps?, elsewhere?}`: o que uma casa precisa ter; `objects` são as peças que resolvem; `elsewhere`, os cômodos aonde a peça vai se não couber no dela (#1234).
- `undoMin`: por quantos minutos de mundo dá para desfazer. Campo ausente = sem aquela obra; referência quebrada recusa o cenário com o caminho do campo.

Um pacote ou o jogador acrescenta telhado, cômodo pronto e essencial como acrescenta móvel: outra entrada na lista, sem código.

## Os verbos (`interact {kind:"home"}`, com `/home/check` antes)
| Verbo | O que faz |
|---|---|
| `window` ou `unwindow` `:andar:ax:ay:bx:by` | abre ou fecha a janela numa parede de fora que o vizinho não tapa |
| `line:wall` ou `line:open` `:andar:ax:ay:bx:by:n` | `n` trechos de uma vez; a parede que isolaria uma parte já vem com uma porta |
| `room:pronto:andar:x:y:w:h` | o cômodo inteiro: amplia se preciso, paredes, porta, tinta e tipo |
| `kind:tipo:andar:x:y` | muda para que serve o cômodo |
| `roof:telhado`, `roof:original` | troca o telhado, ou volta ao de sempre |
| `storey:add[:x:y]`, `storey:drop` | levanta um andar (a escada em `x,y`) ou tira o de cima, se está vazio |
| `undo` | desfaz a última mudança desta pessoa na casa |

Toda obra é tentada numa cópia (`HomeBuilding`): só vale se ninguém fica preso, e nenhum móvel fica atravessado, sem chão ou sem acesso.
O dinheiro vai da carteira ao caixa da loja de móveis, como nas obras de sempre; desfazer o traz de volta do mesmo caixa.

## O que o motor guarda (`Building.Edit`)
Janelas mudadas (só as diferentes das de sempre), tipos dados, telhado, andares, escada, o total gasto em obra e a fila do desfazer (o que cada obra mudou, nunca
a casa inteira: a obra que outra pessoa já mudou por cima deixa de voltar). Tudo fora do JSON quando
vazio: o save antigo abre e a casa sem obra não muda. As janelas "de sempre" saem de `CellNoise`, o mesmo sorteio que o cliente usa para desenhar.

## Quem mais usa
- **Moradores**: a planta, os cômodos e o chão do passo já leem `Building.Edit`; a cama posta no andar novo é a que o motor oferece a quem vai dormir.
- **Humor**: janela e telhado somam na beleza do cômodo, que já pesa no humor.
- **Vagas**: o andar novo é da família; não abre vaga para outra (`DwellingCapacity`).
- **A rua**: `HomeLooks` manda a planta ampliada, os andares, o telhado e as janelas; só a casa com obra custa algo.

## Na tela
Dentro de casa há o botão **Construir e mobiliar** (tecla B, ou a escolhida nas Opções). `buy_mode.gd` é o painel; `home_build/build_studio.gd` tem a busca,
a prévia, as ferramentas novas, desfazer (Ctrl+Z), refazer (Ctrl+Y: pede o mesmo verbo de novo) e a conta. O que falta é um botão que leva à loja.
`home_build/home_looks.gd` diz ao desenho, por dentro e por fora, que telhado e que janelas a casa tem.

## Limites
- Telhado de forma escolhida só na planta retangular; na recortada muda só a cor.
- `sellp` (vender do depósito) não se desfaz; a encomenda que a loja ainda faz espera ficar pronta. Se a última mudança não pode voltar (a loja já vendeu a peça), as de antes esperam por ela.
- Não há compra de lote, modo sem dinheiro, nem guardar e trocar plantas; os moradores usam a obra, mas não decidem uma sozinhos (#1365 segue aberta para isso).

Testes: `HomeBuildingTests`, `client/godot/tests/test_build_studio.gd`.
