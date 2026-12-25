# Salário, preço e quadro que reagem (#170)

A tabela do cenário (salário por ofício, preço da ferramenta) deixa de ser o valor pago e vira a **referência**. As
quatro peças moram em `EconomyRules.Reactive` (`ReactiveRules`); cada uma nula = a tabela fixa, com o mesmo hash.

## Salário (`Wage`, `WageMarket`, `ShopManagementSystem`, mensal, antes do giro e da folha)
- Cada oficina paga `Workplace.WagePm` milésimos da tabela (faixa 800 a 1600).
- **Sobe** até 4% da tabela por mês quando a encomenda ou a terra pede mais gente, ninguém do ofício está sem emprego e
  a mão a mais rende mais do que custa, ao preço de venda. O teto é o que a venda da oficina paga, menos 10% de margem.
- **Fazenda comum (#168):** até a tabela, a regra acima. Acima dela, só com o caixa na reserva de giro: o preço que repõe o
  caixa não vira salário. Falta de gente na terra continua a subir o salário, paga do que sobra.
- **Cai** só 1% por mês (rigidez) quando sobra gente do ofício, a venda não paga a folha ou o caixa não cobre três meses.
- **Habilidade e gosto:** a folha da oficina se reparte pelo rendimento de cada um (habilidade × gosto pelo ofício) em
  volta da média. O total não muda: o hábil ganha mais e o aprendiz menos.
- **Quem lê:** a folha, a escolha de emprego (oficina que paga acima da tabela puxa gente), o jornal da obra (o pedreiro
  larga o ofício se a obra paga mais que o salário real) e o crédito do trabalho no cérebro.
- Evento `WageChanged` só quando o salário passa por um décimo da tabela.

## Preço da ferramenta (`CraftPrice`, `CraftPricing`, uma vez por semana)
- Custo = a folha da oficina repartida pelo que os clientes gastam por mês. Preço pretendido = custo + 25% de margem,
  até o dobro com a encomenda toda sem estoque que a cubra.
- **Concorrência:** com outro vendedor com estoque, tenta ficar 5% abaixo dele, nunca abaixo do custo.
- Anda 10% do caminho por semana, dentro do piso e do teto do cenário.

## Preço e compra de comida (`FoodDemand`)
- O preço da comida já reage ao celeiro e à entressafra (AD-135, AD-191). A novidade é a **compra**: a venda guarda o
  preço de costume (média de um ano) e, acima dele, a casa leva (costume ÷ preço)^0,4 do que levaria, no mínimo 40%.
- Quem compra menos gasta a despensa; quem não tem despensa passa fome antes. Nenhuma regra decide a fome.

## Quadro que encolhe (`Layoff`)
- Oficina por encomenda com mais mãos do que a encomenda paga por dois meses seguidos solta as contratadas por último.
  O dono fica, e a última mão também. O evento `Fired` leva o motivo `encomenda-caiu`.
- Vem antes do capital de giro (AD-155): a mão sem serviço sai antes de o caixa faltar. A fazenda segue a regra da terra
  (AD-149).

## O que se mede
`demography-report` escreve por seed `salario …` (salário e preço por ano, correlação entre habilidade e salário:
`corr_colegas` compara colegas da mesma oficina no mesmo ano; `corr_habilidade` junta o século e mistura a época de
salário alto e gente nova com a de salário baixo e gente hábil) e
`trabalho …` (demitidos, volta ao trabalho e **mobilidade social**: filho de casa pobre que chega a dono). `LW_AG` liga
e desliga peças: `noreact`, `nowage`, `nocraft`, `nodemand`, `nolayoff`.

Percentuais e faixas são estimativas de jogo sem fonte firme: calibráveis no cenário (`"Reactive": {}` liga o padrão).

## Limites
- Sem a #168 a fazenda comum vende o grão perto do piso, a venda não paga a tabela e o salário dela tende ao piso da
  faixa. Com a conta fechada pela #168, ele fica perto da tabela.
- Guilda que fixa preço é a #116; comércio entre cidades é a #120.
