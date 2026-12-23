# Posse e mercado de casa e terra (#171)

Toda casa e toda parcela de terra arável têm um dono a cada tick: uma pessoa ou a comuna. As regras moram em
`EconomyRules.Tenure` (`TenureRules`); nula = ninguém é dono delas, com o mesmo hash. O livro é `WorldState.Titles`
(estado novo no snapshot, ausente quando vazio).

## Quem começa dono
- **Casa:** a família que mora nela; a casa nova, quem a encomendou; a vazia sem ninguém, a comuna.
- **Terra:** a comuna. A terra arável de cada fazenda (AD-149) é dividida em parcelas de ~3,5 ha.
- **Chão da parcela:** cada uma tem células só dela, perto da fazenda, fora de prédio, calçamento e água. Quando uma
  obra toma o chão, a parcela é demarcada de novo no mesmo tick. As células são o lugar no mapa, não a área: uma vila
  de 100 pessoas lavra 140 ha e o mapa dela tem ~1,6 ha.

## Preço
- **Casa** = jornais e material da obra × tamanho × estado (idade) × procura (famílias sem casa menos casas vazias).
  Se o cenário dá preço ao imóvel (`Pricing`), a base é ele. O jogador vende pelo mesmo preço (AD-197d).
- **Terra** = renda de um ano × 15. A renda é 10% da última colheita que cabe à parcela.

## Como a posse muda (`PropertyTransferred`)
- **Jogador:** a casa de quem é conduzido não compra nem troca de casa sozinha, e ele não compra terra sem ordem.
- **Venda:** quem entra numa casa vazia compra, aluga, ou mora de graça se é parente do dono. Cada família dona pensa
  em trocar uma vez por ano: por casa maior, mais perto do trabalho ou herdada.
- **Terra:** uma parcela por mês e por cidade. Vende antes quem tem parcela de dívida atrasada, depois a comuna, até
  metade da terra. Compra quem tem mais moeda parada; quem já tem terra pesa menos.
- **Herança:** pela norma do cenário (AD-150). A casa fica com quem já mora nela. A cota de sócio se divide no espólio.
  Sem herdeiro, a casa e a terra voltam à comuna.
- **Penhora:** a garantia passa ao credor pelo preço do dia; o que passa da dívida ele devolve até onde tem moeda.

## Morar (`HouseOccupied`)
O aluguel sai da família para o dono todo mês. Com mais de 3 meses de atraso, ou com a casa penhorada, a família tem
30 dias para achar outra: vazia, de parente, ou de favor na menos cheia. Ninguém fica sem teto ao fim do prazo.

## Crédito e corte
- Se a oficina não basta, o fundador dá a casa ou a parcela em garantia: o teto do empréstimo sobe e o medo do credor cai.
- No calote, o credor que não é parente leva a dívida à corte (`DebtJudged`): parcelas que cabem em 25% do salário da
  casa, sem acréscimo, e má fama para o devedor. Quem falha de novo dá calote.
- A reabertura da oficina pode trazer sócio novo; as cotas de antes encolhem na proporção.

## O que se vê e se mede
A ficha do prédio mostra o dono da casa. `posse …` no `demography-report` conta trocas, calotes por pessoa-ano, dias sem
teto e terra particular. `LW_AG=posse` liga a regra na vila padrão.

Os números são estimativas de jogo, com fonte a conferir; todos trocam no cenário (`"Tenure": {}`).
