# Para onde vai a moeda (#168)

A moeda do mundo é inteira e a soma não muda. O que se decide aqui é **em que mãos ela fica**. Antes da #168 quase
toda a venda era de comida, a fazenda comum dava prejuízo coberto pelo cofre todo mês, o ferro só ia para a fazenda e o
que sobrava parava na cidade. As quatro peças moram em `EconomyRules.Circulation` (`CirculationRules`); cada uma nula
= como antes, com o mesmo hash.

## Ferro das casas (`HomeWares`, `HomeWaresSystem`, mensal, depois da folha)
- Cada casa quer um jogo: 3 kg de panela e fogo, mais 1 kg por adulto (faca, ferramenta de quintal). Gasta 12% ao ano.
- O jogo em uso não vira matéria-prima de invenção; só o que passa dele. A carteira de quem um jogador conduz não compra sozinha.
- Compra o que falta da oficina mais barata da cidade, só com a moeda acima de 20 dias de jornal por morador.
- O que ela podia pagar e não havia pronto vira encomenda da cidade (`City.Commons.WareOrders`), somada ao livro de
  encomendas da oficina (`ToolMechanic.OrderBook`): o ferreiro trabalha porque a casa pediu.
- O ferro mora no estoque da casa: herança, mudança e furto já o levam. O desgaste sai como recurso consumido.
- **Consequência:** sem peça nenhuma a despensa estraga o dobro (`BareSpoilage`), na proporção do que falta.

## Origem do ferro (`Ore`, `OreMechanic`)
- O minério é do brejo da cidade: 5 de minério por 1 de ferro, 40 por pessoa e dia, a ida até a água mais perto da
  oficina come a jornada. Quem forja é quem cava, então cavar tira tempo da bigorna.
- O depósito tem fim (200 mil) e recresce devagar (mil por ano, sem perder a fração do dia). Esgotado, só sai o que recresceu.
- O minério é cavado e fundido no mesmo dia: não há estoque dele. Sem comércio de ferro bruto entre cidades por ora.

## Fazenda comum que fecha a conta (`CommonFarm`)
- **Preço:** nunca abaixo do que paga a folha e a ferramenta do ano, repartido pelo que a cidade come. Com o caixa
  abaixo da reserva de giro o preço sobe (até o dobro, no caixa vazio); acima dela, desce. Teto e piso do cenário valem.
  O celeiro que não cobre até a próxima colheita encarece o grão **em cima** desse custo, não do piso.
- **O preço cobre a folha da tabela, não o salário que reagiu (#170):** a fazenda paga acima da tabela só com o caixa na
  reserva, e enquanto paga acima dela o preço não sobe para repor o caixa. Sem isso os dois se empurravam: o preço de
  repor o caixa virava salário, o salário esvaziava o caixa, e o preço subia de novo (`PriceRecoversRaises`,
  `LW_AG=wageloop`, traz o laço de volta para medir).
- **Grão no salário:** com o caixa curto, até metade do salário vai em grão do celeiro ao preço da venda, até encher a
  despensa da casa (45 dias por morador). Só sai o que passa do que a cidade come até a próxima colheita: na carestia
  ninguém recebe em grão o que falta à ração dos outros. Quem recebe grão não paga imposto sobre ele.
- **Cidade:** cobre só até um mês de folha. É socorro, e não mais o jeito normal de a fazenda pagar.

## O cofre da cidade (`CityPurse`, `CityPurseSystem`, mensal, depois do lucro)
Enquanto não há governo que decida (#117), a regra lê o estado:
1. guarda 60 dias de jornal por morador para a fome (a esmola e o empréstimo saem daí);
2. acima disso, não cobra imposto do salário;
3. reforma o celeiro da fazenda comum quando o grão salvo em 5 anos paga a obra: obra de verdade, com turma de jornal
   (`BuildKind.Granary`, [build-works.md](build-works.md)); a perda do celeiro cai pela metade e volta em 20 anos. A cidade
   separa o dobro do jornal estimado e, sem braço, cobre até quatro altas da oferta (tudo em `CityPurseRules`);
4. reparte 10% ao mês do que ainda sobra, por morador (evento `CommonsShared`).

A partilha enche as carteiras, e quem tem muito guardado recusaria o trabalho por dia para sempre. Com ela, o tempo parado gasta
essa recusa: some em 60 dias, o prazo em que a pessoa já procura vaga fora ([day-labour.md](day-labour.md)).

Poço, ponte e prédio com função própria são da #124.

## Moeda do começo (`EconomyRules.InitialCoin`, [ADR-0088](../adr/ADR-0088-moeda-do-comeco-repartida.md))
Reparte a soma que o cenário já declara: 12 meses de folha em cada oficina, 15% do resto na cidade e o que sobra nas
casas, desigual (lognormal, semente do mundo). Só age na criação do mundo. Vem ligada na vila padrão; `LW_AG=nocoin`
deixa a moeda nos caixas declarados.

## Como medir
`demography-report` escreve por seed `moeda …` (parte de cada lugar e Gini por década) e `circulacao …` (ferro vendido
às casas, minério, grão no salário, socorros, partilha, celeiros). `LW_AG` liga e desliga peças: `nocirc`, `nowares`,
`noore`, `nocommonfarm`, `nopurse`, `nocoin`. A faixa por década fica em `tests/baselines/coin-distribution.json`.

Números de jogo de ferro, minério, reserva e reforma são ordens de grandeza sem fonte firme: calibráveis no cenário.
