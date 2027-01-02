# Roupa de hoje por peça, lojas e uniformes (#1534)

Nos mundos de hoje cada conjunto do guarda-roupa ([clothes.md](clothes.md)) é feito de **peças**: camiseta, camisa, jeans,
saia, vestido, terno, moletom, jaqueta, tênis, sapato, boné, roupa de banho… Tudo em `scenarios/catalog/fashion.json`
(um pedaço de catálogo que o mundo liga em `CatalogExtends`): peça, cor, estampa, preço ou loja nova não pede código.
Mundo sem ele (aldeia, pré-história) fica idêntico, e save antigo abre igual (`Parts`, `Spare` e `Chosen` só existem se usados).

## O dado (`Clothes.fashion`)
- `pieces`: `id`, `name`, `slot` (`full`, `top`, `bottom`, `over`, `feet`, `head`), `kinds` (em que tipo de conjunto entra; vazio: só por
  uniforme ou por compra do jogador, como a roupa de banho: o jogo ainda não tem onde nadar), `shape` (o corte que o cliente desenha), `price`, `colors`, `prints`, `warmthC`, `hotC`/`coldC`, `formal`,
  `ages`, `sex` (peso), `traits` (personalidade), `tag` (que loja vende).
- `stores`: tipo de lugar → `priceFactor`, `tags`, `used` (brechó). `newShoes`: a chance de levar também um par novo. São lojas do mapa: tipos 310 (popular), 311 (butique),
  312 (brechó), 313 (calçados), 314 (esportes), com atendente no balcão (`Careers.moda`…, `onSite`; `places[].staffed`: só vende com ele lá;
  `ownerServes`: sem empregado nenhum, o dono atende), horário, móveis e estoque que o fornecedor repõe.
- `uniforms`: `careers[]` (os ofícios que o usam) → `pieces[]` (peça e cor) (enfermagem, polícia, cozinha, obra, entrega, bombeiro, balcão…).
- `effects`: `formalInterview` (formalidade na entrevista), `niceBond`/`niceFrom`/`niceUntil` (boa impressão de quem ainda mal se conhece), `hotAboveC`
  (a sensação, com o calor das peças, em que a roupa incomoda).

## Como cada um se veste (`Fashion`)
A escolha é sorteio semeado pesado por idade, sexo, personalidade, clima (a tarde típica do mês), ocasião e dinheiro
(`weeklyMeans`): quem tem pouco foge do preço, compra no brechó e repete roupa gasta. No calor, veste a mais leve das limpas. O calçado vem da sapataria da cidade, quando há uma. Loja: `Fashion.StoreFor` (bolso e distância
entre as que têm estoque). A ida, o pagamento e o provador são os da #316; na volta a pessoa veste o que comprou.

## O jogador (`FashionShop`)
A oferta `fashion` sai da loja e do guarda-roupa de casa: araras (o que há hoje, `rackDays`), peças soltas e conjuntos. Verbos `buy:`,
`return:` (até `returnDays`, pelo que pagou), `swap:` (a peça entra no conjunto do corpo; a que saiu fica solta), `wear:` (vai ao guarda-roupa).
No cliente, `fashion_panel.gd` com o espelho (`fashion_mirror.gd`), que prova só na tela.

## No corpo (cliente)
`outfit.parts` = `[{slot, shape, name, color, print?}]`. `fashion_look.gd` traduz o corte em molde, manga, barra, desenho do peito e cores. A
pessoa de perto usa o material de todos (`person.gdshaderinc`): estampa, botões, gravata, distintivo, faixa refletiva e avental são
desenhados no shader, na posição do corpo parado; a saia corta a malha no joelho; a aba do boné é uma tira de malha. Nenhuma
textura, material ou nó por pessoa; a túnica de aldeia não leva dado a mais. O boneco simples recebe as mesmas cores e cortes.

## Consequências
Calor vestido (soma das peças): ajuda no frio e, demais para o tempo, deixa a pessoa incomodada (humor); entrevista (terno ajuda, regata atrapalha); conversa com quem está bem vestido
aproxima um pouco no começo; uniforme do empregador. **Fora daqui:** ser reconhecido ou se disfarçar pela roupa é a #882.

## Onde está ligado
Os nove mundos de hoje com catálogo de carreiras. Cidade grande tem as cinco lojas; bairro pequeno, a popular ou o brechó.
Testes: `FashionTests`, `test_fashion_1534.gd`.
