# Comida por tipo: validade, saciedade, dieta e a lista pelo gosto (#505, AD-365)

> Para humanos. Código: `FoodNutrition`, `FoodBasket`, `FoodSpoilage` (`WearAt`, `Take`, `Stash`), `Groceries.CounterList`,
> `PhysiologySystem` (o teto da saúde) e `ObjectUsage` (a fome do uso). Domínio: `FoodKind`, `DietRules`, `ThriftRules` (Domain/Objects).
> Dado: `Spoilage.items[].kinds[]` (`life`, `sate`, `fun`, `diet`, `taste`), `items[].diet`, `Spoilage.diet` e `Spoilage.thrift` de
> `scenarios/catalog/home-life.json`. Sem esses campos, o mundo é o da #420 ([pregnancy-cravings](pregnancy-cravings.md)).

## Validade por tipo (`life`)
- O desgaste do lote divide pela validade do alimento no lugar de guarda **vezes o fator do tipo** (fora do freezer: o congelado
  guarda todos pelo tempo longo do dado). Na geladeira (168 h): peixe 0,3 (~2 dias), frango 0,45, carne 0,6 (~4 dias), fruta 0,8,
  verdura 1, pão 1,5, ovos 3, chocolate 20. O peixe estraga antes da carne no mesmo lugar; a fruta antes do pão.
- A guarda pelo tipo (`FoodSpoilage.StashByKind`, casa com freezer): cada tipo vai à geladeira só o que se come dele antes de
  passar (a janela pela validade dele) e o resto ao freezer, o que passa antes primeiro: o peixe e o frango da compra da semana congelam, o ovo fica.
- O resto da regra do estragado é a de sempre ([food-spoilage](food-spoilage.md)): o que passa vai primeiro ao prato, quem cheira joga fora.

## Saciedade e diversão (`sate`, `fun`)
- O prato soma o que a pessoa come unidade a unidade (`FoodSpoilage.Take`); o mantimento seco e o que não tem tipo valem 1.
- `sate` abaixo de 1 (sorvete 0,4, chocolate 0,5, fruta 0,75, pão e verdura 0,9): a fome sobe menos no uso (o lanche dá menos; a
  refeição até encher dura mais e pode acabar no teto do catálogo antes de encher). O cliente vê a seta da fome mais curta.
- `sate` acima de 1 (carne 1,25, frango 1,2, peixe e ovos 1,15): enche igual e o excedente vai para a **reserva** da pessoa (até
  `diet.bankMax`, 40), que volta à fome a cada hora até `release` (0,5) da queda dela: a fome cai pela metade por algumas horas.
- `fun`: a diversão de comer uma unidade (sorvete 8, chocolate 6, fruta 2), além da do desejo da gestante.

## Dieta (`diet`, bloco `Spoilage.diet`)
- Cada pessoa tem a qualidade da dieta (0 a 1): a média móvel diária (`days` 21) do valor do que comeu no dia. Sem tipo: `base` (0,6,
  o mantimento seco e a refeição sem tipo); `items[].diet` (o arroz e feijão do aperto, 0,5). Quem ainda não comeu: `start` (0,75).
- Valores: peixe e verdura 1, fruta 0,95, frango 0,9, carne e ovos 0,85, pão 0,5, chocolate 0,15, sorvete 0,1. A refeição do fogão
  herda o tipo do que foi para a panela. A cesta comum dá ~0,75–0,85.
- Abaixo de `poorBelow` (0,5), pela fração da pobreza (0 na linha, 1 na dieta 0): o **teto da saúde** cai até `health` (12) pontos
  (a fisiologia diária desce a saúde 1 ponto por dia até ele, sem matar) e o **sono** cai até `tired` (0,6) por hora acordado (menos energia).
- Medida por construção (`FoodKinds505Tests`): 28 dias só com comida de valor 0,05: dieta 0,23, saúde 93 (a boa: 100), sono
  acordado 65,9 contra 69,0. Ninguém morre nem desaba.

## A lista pelo gosto e pelo preço (`taste`, bloco `Spoilage.thrift`)
- Gosto da pessoa pelo tipo: 1 ± `taste`, sorteado uma vez pela semente do mundo (`DrawFor("food-taste", pessoa·64 + tipo)`), sem estado.
- A cesta da casa: `share` × o gosto médio dos moradores × (1 − aperto + aperto / `price`). O aperto no balcão: o dinheiro que se
  pode gastar sobre o custo da lista, de 0 (acima de `comfort` vezes, 3) a 1 (até o custo). No aperto entram mais verdura e ovo, menos peixe.
- A sacola paga a cesta que leva: a parte fresca (`share` 0,5) pelo preço médio da cesta sobre o do dado (`FoodBasket.PriceFactor`).
  O aperto fica na ida (`GroceryTrip.Tight`) e a volta guarda a mesma cesta. A despensa de partida também segue o gosto da casa.
- No aperto de verdade (#360, o básico e o fiado), o fator nunca passa de 1.

## Jogador
- As mesmas regras no corpo do jogador: o lanche, a refeição, a reserva, a dieta, o gosto na lista e o preço no balcão.
- Contrato aditivo: `CareerView.food.diet {quality, poor}` (a dieta de quem olha; nula sem o dado ou antes de comer).
  Painel **O**, "Casa e compras": "Dieta: variada (82%)", "Dieta: razoável (61%)" ou "⚠ Dieta pobre (38%): menos energia, a saúde
  cai devagar". Teste do cliente: `test_groceries.gd`.

## Números
Ver a medida (60 dias × 8 sementes, controle = sem o dado) em AD-365 ([decisions-log](../decisions-log.md)) e no PR da #505.
