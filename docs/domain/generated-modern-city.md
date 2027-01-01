# Como o motor pode montar sozinho uma cidade como Megalópolis (análise, #1369)

Megalópolis e Miudópolis foram desenhadas por um programa de ~380 linhas, fora do motor. O que esse programa tem de útil não é o desenho: são as **regras** que ele segue. Esta página diz
quais são, o que o motor já faz de cada uma, o que falta, e em que ordem. Nada aqui está feito, salvo a coluna «já existe».

## O que dá a cara da cidade

| Regra do desenho | O que o motor já tem | O que falta |
|---|---|---|
| Malha de ruas: quadra de 14 células, rua de 4, uma avenida mais larga | `StreetNetwork`: largo, rua principal, travessas e vielas; largura e distância por `CityLayoutRules` | a **quadra** como peça; hoje a travessa sai da principal e não fecha volta |
| Rio corta a malha; ponte rua sim, rua não | o traçado escolhe o eixo mais seco; ponte e vau por obra ([river-crossing.md](river-crossing.md)) | seguir a mesma rua do outro lado, com a ponte reservada no traçado |
| Torre no meio, prédio médio em volta, casa na beira | `LotProfiles` escolhe o lote pela riqueza e pelo ofício; `BuildingValuation` avalia prédio | **preço do chão**: o lote disputado pede mais andar |
| Prédio diferente do vizinho | plantas desenhadas (`Plan`) por tipo, com catálogo | a construção **escolher** entre as plantas do tipo pelo lote e pelo dinheiro |
| Praça e parque | o largo da fundação | quadra que ninguém constrói, por compra da cidade |
| Comércio na avenida, indústria longe | oficina e mercado na principal; incômodo por tipo (`Places.NuisanceByLocationType`) | nada na regra; só a escala |
| Fachada, letreiro, calçada, faixa, sinal, árvore | o cliente desenha pela superfície da rua e pelo tipo do prédio, em qualquer mundo | nada: já não depende de Megalópolis |
| Fazendas: estradas em malha, sítio a cada tanto, talhões | lavoura e quintal por casa | **gleba**: o campo repartido em talhões por dono |
| Rodovia e placas entre cidades | `Presentation.highways` desenha a curva que o cenário manda | nascer do caminho mais usado entre duas cidades |

## A peça que muda tudo: o preço do chão

Um só número por quadra, refeito uma vez por ano: quanta gente passa ali (o `wear` que `GroundLedger` já conta), quanto falta até o trabalho, a água e a praça, menos o incômodo dos vizinhos. É
o que explica o resto sem mandar em nada:

1. Quem constrói põe tantos andares quanto o chão paga: `andares ≈ preço do chão ÷ custo de mais um andar`, com o teto que a técnica do mundo permite (madeira 3, tijolo 6, aço com elevador
   40 ou mais). A torre aparece no centro porque o centro é caro. Numa vila medieval a mesma conta dá dois andares.
2. O aluguel e a venda usam o mesmo número. O pobre vai para longe, e o bairro muda de cara quando a renda muda.
3. O prédio baixo em chão caro vale menos que o terreno: alguém compra, derruba e ergue outro. É assim que a cidade troca de pele.

## O estilo, no criador de mundos

O estilo diz o que é possível, nunca onde fica cada coisa. Um bloco de dado, que outro jogador também escreve:

| Campo proposto | Moderna | Medieval |
|---|---|---|
| `Block` (quadra: largura, fundo, irregularidade) | 14×14, 5% | 9×20, 60% |
| `Avenue` (cada quantas ruas, largura) | 4 em 4, 6 células | nenhuma |
| `Plans` (tipos de planta, com a classe de altura e o chão mínimo) | casa, sobrado, loja, prédio, torre | casebre, casa, sobrado, oficina |
| `MaxFloorsByTechnology` | aço: 40 | madeira: 3 |
| `ParkEveryBlocks` | 12 | 0 |
| `Countryside` (gleba, tamanho do talhão, estrada) | 40×30, cascalho | 12×60, trilha |

O criador mostra «Cidade moderna», «Vila medieval» e assim por diante, com uma prévia do traçado daquela semente. Megalópolis passa a ser só uma semente com os prédios famosos (`AuthoredBuildings`) por cima.

## Nascer pronta ou crescer

As duas coisas, com a mesma regra. Na criação, a história roda em resumo: a cidade começa pequena no rio ou no cruzamento, e a cada década da história o preço do chão manda erguer, derrubar e abrir
rua, com o RNG semeado do mundo. Depois, o jogo segue pela obra de verdade. O motor já faz isso com o chão pisado (`SeedHistory`); falta fazer com os prédios.

## A ordem, do que rende mais ao que rende menos

1. **Quadra e avenida** no `StreetNetwork`, ligadas pelo estilo; sem o bloco, o traçado de hoje, célula por célula. Já muda a cara de toda cidade moderna.
2. **Escolha da planta** pelo lote entre os desenhos do tipo. Acaba com a fileira de casas iguais.
3. **Preço do chão e andares**. Surge o centro alto e a beira baixa.
4. **Rio com ponte reservada** e **parque**.
5. **Gleba e estrada do campo**; a rodovia pelo uso.
6. **Trocar de pele**: comprar, derrubar e erguer mais alto.

## O que pode dar errado

- **Vazio.** Megalópolis tem 205 prédios e pouca gente dentro; gerada, a cidade de 200 prédios pede milhares de pessoas. Quem não é simulado um a um é a população agregada (`AggregatePool`), que já
  existe, mas ainda não ocupa janela, rua nem emprego à vista.
- **Custo.** A busca de lote já foi 97% da criação de um mundo. A quadra ajuda, porque troca a busca célula a célula por uma lista de lotes. O preço só muda uma vez por ano. O limite segue o de sempre:
  até 3% por pessoa.
- **Mundo salvo.** O traçado é derivado e não é gravado. Mudar a regra de quem não pediu o estilo moveria a rua de um mundo antigo: por isso o bloco é opcional e o padrão não muda.
- **Uniformidade.** Malha perfeita parece maquete. A irregularidade vem do terreno, do rio e do caminho que já existia antes da rua, não de um sorteio solto.

Como saber que deu certo: em cinco sementes, medir a altura média por distância do centro, quantos prédios vizinhos são iguais, quanto do chão é rua (em cidade real, na ordem de um quarto; confirmar a fonte), toda porta
com caminho até a rua, e o tempo de criação do mundo. E, por fim, a foto ao lado da de Megalópolis.
