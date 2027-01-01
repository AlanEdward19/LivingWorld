# Os ofícios dos mundos de herói (#1426)

Nos dois mundos de herói (`campina-do-poente` e `noite-do-berco`), que têm as mesmas cidades, a cozinha, a lanchonete, o supermercado, a enfermagem, a segurança
pública e a beleza existiam na lista de carreiras e no desenho da cidade, mas ninguém contratava. Agora cada uma tem prédio, gente e quem paga.

## Onde está
- `scenarios/catalog/hero-trades.json`: os seis cargos no tipo de prédio da cidade, os horários das portas e a lista de compras com os três
  balcões novos. Vem primeiro em `CatalogExtends`, porque o primeiro catálogo ganha. A lista de compras é uma cópia da de `home-life`;
  `HeroTrades1426Tests` reprova se uma mudar sem a outra.
- `scenarios/catalog/work-places.json`: o corte de cabelo na cadeira do barbeiro e a vontade de ir cortar.
- Os dois períodos: os locais, onze moradores novos em cinco casas e os empregos do começo.

## Quem faz e quem paga
| Ofício | Local | Gente | De onde vem o dinheiro |
|---|---|---|---|
| Cozinha | Restaurante da Baía | 2 novos | a refeição vendida e, quase tudo, a nota de fora |
| Lanchonete | Lanchonete da estrada | 2 novos | a refeição vendida e a nota de fora |
| Supermercado | Mercado da Avenida | 2 que já trabalhavam lá | a comida vendida e a nota de fora |
| Enfermagem | Hospital Santa Clara | 3 novos | a cidade, 43 por morador por semana, e a consulta |
| Segurança pública | Delegacia Central | 2 novos e 1 sem emprego | a cidade, 48 por morador por semana |
| Beleza | Barbearia do Lino | 1 novo | o corte e a nota de fora |

A nota de fora e o serviço público estão em [service-income](service-income.md). Ninguém saiu do trabalho com comida.

## De onde a cidade tira o dinheiro
Os seis ofícios custam à bolsa de Megalópolis uns 0,3 milhão por ano. Quem cobre é quem guardava lucro pago por ela:
- a redação recebia 1,5 da folha e recebe 1,0: o caixa dela fica onde começou;
- a corporação recebia 1,5 e recebe 0,8: banca o resto com os 6 milhões que tem;
- os bombeiros de `campina-do-poente` recebiam 45 por morador, quase o dobro da folha, e recebem 26.

Com isso a bolsa não cai mais depressa do que caía antes dos ofícios (ver Limites).

## O que muda no mundo
- O doente paga a consulta ao hospital se há alguém de plantão (`consults`). O tratamento é o mesmo com ou sem enfermeiro.
- O Mercado da Avenida vende comida a 2 (era 4) e vira a segunda maior loja das casas de Megalópolis.
- Quem está mal arrumado vai à barbearia, paga e sai mais limpo e menos só.

## Limites
- A delegacia só tem emprego e salário: a ronda e a investigação não olham quem trabalha nela.
- Um segundo posto vago no mesmo local só reabre quando não há ninguém do cargo ali (regra de `onSite`).
- O Centro Médico e a Delegacia de Miudópolis continuam só desenho: a bolsa da cidade pequena não paga as duas folhas.
- **A bolsa de Megalópolis ainda cai**, como já caía: de 0,55 a 0,61 milhão no primeiro ano, de 4 milhões. Nesse ritmo seca no sétimo ou no
  oitavo ano. O imposto não sobe: a cidade paga aposentadoria, hospital e delegacia antes, e quem vive da nota de fora corta posto. O restaurante
  fica sem cozinheiro em meses; a redação, que só empata, perde de 240 a 270 mil por ano e tem 900 mil em caixa.
