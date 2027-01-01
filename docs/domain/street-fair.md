# A feira de rua (#349, #788, #1027, #1122)

> Para humanos. Código: `FairSellers`, `FairGround`, `Groceries` (`FairDue`), `PastimeOuting`, `ShoppingLoader.MealsOut`.
> Dado: `Shopping.groceries.stores[].fair` e o passatempo `fair-stroll` em `scenarios/catalog/home-life.json`; dia e horário em
> `Careers.places` (`careers.json`). Testes: `Fair788Tests`, `FairSellers1027Tests`, `FairMemory1122Tests`, `client/godot/tests/test_fair_stalls_788.gd`.

## O que é
No dia de feira há barracas no largo. Cada uma só abre com alguém vendendo nela, e os fregueses chegam ao longo da manhã.
Sem `fair.sellers` no dado a feira abre sozinha, como antes, com o mesmo hash.

## Quem vende (`fair.sellers`)
- Na manhã de feira, cada adulto (`minAgeYears`) que mora perto decide uma vez se vende: a chance é `chance` (0,4) mais `jobless`
  (0,5) para quem não tem emprego. Quem tem turno, compromisso, fome ou doença não vai.
- Cabe uma barraca a cada `homesPerStall` (5) casas a até `nearMin` minutos, até `stalls` (4), e só com `perStall` (30) unidades de
  mercadoria para cada. O bairro de cinco casas tem uma barraca; com sessenta moradores, as quatro.
- A pessoa toma café, sai de casa e fica até a feira fechar. Não vai por menos de `minHours` (2) horas.
- Na volta traz o fresco que falta em casa, pelo preço da barraca; a casa não vai à feira outra vez naquele dia.
- Ganha `cut` (metade) do que a barraca dela vende, na hora. O resto é do caixa da feira, que paga o fornecedor.
- A cada `pauseHours` (2) bebe, vai ao banheiro (`pauseGains`) e, com fome, come uma unidade da banca, paga da carteira.
- Quem é preso ou levado deixa a barraca, que fecha. A feira sem barraca aberta não conta como comida à venda para quem tem fome.
- No mapa ela fica ao lado da mesa, junto da parede, e deixa a frente livre para o freguês.

## Quem vai
- **A compra**: a casa com menos de `belowDays` dias de fresco. Cada casa tem a sua hora naquele dia, mais cedo quanto menos fresco
  tem; sem nenhum, vai na abertura.
- **Ninguém sabe de longe se há quem venda.** A casa conta com a feira até dar com ela vazia; cada ida perdida seguida corta a
  vontade de ir (`doubt`, ausente: metade), e uma feira com gente a devolve. Quem conhece quem saiu para vender ouviu dele e vai.
  Quem chega e acha a barraca escolhida vazia procura outra aberta; sem nenhuma, espera um pouco se alguém ainda vem
  montar ([cuidado de si](self-care.md)) ou volta sem nada, e a casa não tenta a feira outra vez naquele dia.
- **O passeio** (`fair-stroll`): quem está à toa em casa vai ver gente, mais quem está com pouca companhia. Come algo da banca se
  tem fome.
- Quem chega vai para a barraca com menos gente e troca umas palavras com quem vende, pela regra do balcão (`Social.rules.work`).
- O jogador compra do mesmo jeito, e metade do que paga é de quem vende. A feira do dia aparece na roda
  mesmo sem ninguém vendendo: ele também só descobre ao chegar.
  A barraca se encosta numa parede: de dentro daquele prédio não se compra através dela (`MealsOut349Tests`).

## Medido (sábado, 8 moradores)
Em 12 sementes sempre houve quem vendesse a manhã toda, com 1 a 6 idas de fregueses, em horas diferentes. Das 12 às 13 h quase não
há ninguém: é a hora do almoço em casa. Com 60 moradores (4 sementes) foram 4 vendedores, 31 a 43 idas e fregueses em todas as
horas. Em 47 sementes de 14 dias, as idas
de compra foram de 3,5 para 3,1 por bairro, com 4,2 passeios a mais; a fome, o lixo e as carteiras ficaram como antes.

## Fora desta entrega
Freguês e vendedor de outra cidade; vender o que a própria pessoa produziu (o sandbox não tem quem plante).
