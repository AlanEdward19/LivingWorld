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
  A casa estragada (fogo, vento, batida, poder) vale só a parte de pé, até o conserto ou o fim da obra; em chamas, em ruína ou
  interditada, ninguém a vende.
  Se o cenário dá preço ao imóvel (`Pricing`), a base é ele. O jogador vende pelo mesmo preço (AD-197d).
- Quem mora de favor não é o inquilino: o trato é da família que acolheu, enquanto ela estiver na casa.
- **Terra** = renda de um ano × 15. A renda é 10% da última colheita que cabe à parcela.

## Como a posse muda (`PropertyTransferred`)
- **Jogador:** a família de quem é conduzido não compra nem troca de casa sozinha; a casa e a terra dele não são vendidas
  nem alugadas sem ele, e ele não compra terra sem ordem.
- **Preso e sequestrado (#165):** continuam donos, mas não compram, vendem nem alugam até sair. A casa vazia deles espera.
  O aluguel que já corria continua, a favor ou contra eles.
- **Velho que vai morar com parente (#760):** leva a despensa e continua dono da casa vazia, que pode vender ou alugar.
- **Poço, prédio público e rua (#194, #790):** tomam a célula, não a terra: a parcela é demarcada ao lado, com os
  mesmos hectares e o mesmo dono.
- **Venda:** quem entra numa casa vazia compra, aluga, ou mora de graça se é parente do dono. Cada família dona pensa
  em trocar uma vez por ano: por casa maior, mais perto do trabalho ou herdada.
- **Terra:** uma parcela por mês e por cidade. Vende antes quem tem parcela de dívida atrasada, depois a comuna, até
  metade da terra. Compra quem tem mais moeda parada, até ~14 ha por família (`MaxHoldingHectares`, perto de uma
  *virgate* inglesa). Sem isso, na vila 10 o mais rico comprou as 20 parcelas à venda antes do ano 5.
- **Herança:** pela norma do cenário (AD-150). A casa fica com quem já mora nela. A cota de sócio se divide no espólio.
  Sem herdeiro, a casa e a terra voltam à comuna.
- **Penhora:** a garantia passa ao credor pelo preço do dia; o que passa da dívida ele devolve até onde tem moeda. Casa em chamas,
  em ruína, interditada ou sendo refeita não se penhora: a dívida espera, e o credor tenta de novo todo mês,
  por até outro prazo de cobrança (`DefaultAfterMissedMonths`); depois fica com ela pelo valor do dia.

## Quando a família muda (#192, #173)
- **Criança chefe da casa:** a casa e o contrato ficam no nome do adulto da família que mora ali, se houver.
- **Órfão que vai morar com parente:** continua dono. A casa se aluga, com o aluguel para ele, e não se vende até ele crescer.
- **Casamento:** quem é dono da casa em que mora casa e fica nela; a família que já morava lá continua.
- **Filho que serve em casa alheia:** herda como quem mora na casa dos pais. O criado não é família da casa em que serve: não
  a herda, a renda dele não conta para comprá-la, e o rateio do cofre da cidade não vai para ele.
- **Pai social:** é parente para morar de favor e para herdar a casa.
- **Casa vazia como teto:** só conta para quem quer casar ou mudar de cidade se o dono a venderia, alugaria ou cederia a eles.

## Morar (`HouseOccupied`)
O aluguel sai da família para o dono todo mês. O combinado vale até o contrato mudar, mesmo que a casa se estrague. Com mais de 3 meses de atraso, ou com a casa penhorada, a família tem
30 dias para achar outra: vazia, de parente, ou de favor na menos cheia. Ninguém fica sem teto ao fim do prazo.
Quem junta os meses devidos antes dele paga e fica. O jogador vê o aviso, o que deve e os dias que faltam: a mensagem
quando chega e na última semana, a barra e a lista de metas (`homeNotice` em `GET /players/{id}/time`).

## Crédito e corte
- Se a oficina não basta, o fundador dá a casa ou a parcela em garantia: o teto do empréstimo sobe e o medo do credor cai.
- No calote, o credor que não é parente leva a dívida à corte (`DebtJudged`): parcelas que cabem em 25% do salário da
  casa, sem acréscimo, e má fama para o devedor. Quem falha de novo dá calote.
- A reabertura da oficina pode trazer sócio novo; as cotas de antes encolhem na proporção.

**Por que quase ninguém perde a casa por dívida.** Em 20 vilas × 100 anos (25/12/2026) nenhuma foi penhorada, e não é
defeito: a casa só entra em garantia quando a oficina sozinha não cobre o empréstimo de abrir ou reabrir. Foram
41 desses em 6.932 empréstimos, nenhum com a casa em garantia. O resto é comida fiada (6.888) e giro
(3), que não levam casa. A penhora existe para o caso raro, e o teste
`A_defaulted_pledge_gives_the_house_to_the_lender_and_the_family_is_housed_within_the_notice` a mostra inteira.

## O que se vê e se mede
A ficha do prédio mostra o dono da casa. `posse …` no `demography-report` conta trocas, calotes por pessoa-ano, dias sem
teto e terra particular. Vem ligada na vila padrão; `LW_AG=noposse` desliga.

Os números são estimativas de jogo, com fonte a conferir; todos trocam no cenário (`"Tenure": {}`).

## Mexer na casa em que se mora (#1339)
`HouseConsent.May` vale para reformar (#218), abrir ou crescer a casa aberta (#186) e pôr oficina na frente dela:
- a do próprio dono e a da comuna, sempre; a de parente, se o dono pode responder (vivo, por perto, solto, sem jogador que o conduza);
- a alugada, também só se o aluguel está em dia e o dono não guarda mágoa de ninguém dali (`GrudgeOf` acima de `GrudgeFloor`);
- com ordem de saída, ninguém investe; com alguém da casa conduzido por jogador, a ordem é dele. Sem `Tenure`, como antes.
