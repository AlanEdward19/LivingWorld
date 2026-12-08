# Roupa como estado (#316)

Cada pessoa tem um **guarda-roupa** (`Npc.Wardrobe`): peças de um tipo (casa, trabalho, uniforme, sair,
pijama, agasalho), cada uma com **sujeira** e **conservação**, e um lugar (guarda-roupa, vestida, cesto,
varal). Tudo em dado: o bloco `Clothes` de `scenarios/catalog/clothes.json` (com o guarda-roupa, a
máquina de lavar, a venda dos dois na loja de móveis e a meta de comprar a máquina); o sandbox o liga em
`CatalogExtends`. Sem o bloco, `Wardrobe` é nulo e nada roda. Decisão: [ADR-0058](../adr/ADR-0058-roupa-como-estado.md).

## Sujeira e desgaste preguiçosos
- Sujeira = horas vestida desde a lavagem ÷ `cleanHours` do tipo (1 = suja). Nunca escrita por tick:
  sai de `WornMs` e do relógio na leitura (`Wardrobe.Dirt`).
- Conservação (100 = nova) só cai na lavagem (`wearPerWash` × 0,75–1,25, sorteio `OneShot`); abaixo
  de `wornOutBelow` a peça se desfaz na lavagem.

## Trocar de roupa é um uso
O uso `dress` do guarda-roupa (4 min, `ObjectUsage`). O motivo de agora (`Wardrobe.Wanted`):
dormindo ou na hora de deitar → pijama; no turno e nos `shiftLeadMin` antes de sair → a roupa do
cargo (`careers`: o vigia de uniforme, que o empregador dá: `issued`); frio (`ApparentC` < `coldBelowC`,
só tira acima de `coldBelowC + coldMarginC`) → agasalho; na visita ao vizinho e na ida à loja → `out`
(a roupa de sair, vestida na porta: `Wardrobe.Outing`, com o frio da soleira de casa); senão a de casa. Depois do banho (`freshAfter`)
a troca entra na frente da fila. Chegou em casa na chuva (`CareerWork.EnterHome`) → a roupa molhada pede
troca e a peça tirada vai secar. Falta o tipo → `fallback` (um substituto aceito não é trocado por outro).
A troca é por vontade: a campainha, a conversa e o comando do jogador a interrompem. Saindo para o turno
com a roupa errada, troca às pressas (`hurried`, sem o tempo). A peça tirada volta ao guarda-roupa ou vai
ao cesto a partir de `hamperAt`.

## Lavar e secar
O passatempo `laundry` (tipo novo no `DayPlan`) vale com o cesto da casa em `min` peças: a máquina
(`laundry`, 12 peças) ou, sem ela, à mão (`handwash`, 5): o tanque da pia ou o chuveiro (toda casa lava).
Não começa com a refeição a dois para começar (`HomePlan.MealAtHand`). A peça vai ao varal e volta
`dryHours` depois (× `rainFactor` se chove). Quem lava à mão e junta roupa suja guarda dinheiro para a
máquina (meta `washer` do `DayPlan`, pedaço `"fragment": true` que só acrescenta metas).

## O agasalho, a peça de cima (#359)
O tipo com `outer` no dado (o `cold`, `cleanHours` 60: vai por cima, suja devagar) segue três regras, iguais para NPC e
corpo do jogador (sem a flag, o comportamento antigo):
- **Banho**: não vai ao cesto a cada banho (a regra `freshAfter`); só pela própria sujeira (`hamperAt`).
- **Lavagem** (`Wardrobe.Wash`): o último agasalho do dono (nenhum outro fora do cesto) fica de fora se ele vai sentir
  frio antes de secar: a soleira agora e, pela curva do dia de hoje, as horas até secar em que ele está acordado e fora
  do turno (dormindo, de pijama ou trabalhando não conta). Lava num dia ameno, ou imundo (`outerWashAnywayAt`).
- **Lavar por ele**: sujo (`outerWashAt`) e cabendo a janela, a casa lava sem esperar o cesto encher (cláusula
  `outerDue` do passatempo `laundry-coat`); quem veste o pijama (`laundry.outerOnDress`) com o agasalho no cesto lava
  antes de deitar (seca à noite), se cabe ou se está imundo. Na lavagem o agasalho sujo entra primeiro.
- **Frio**: sem agasalho guardado, veste o do cesto (o menos usado), sujo; a sujeira cobra o que o dado já cobra
  (higiene, humor). Com o único agasalho no corpo no frio, não o troca pela roupa de casa; só a chuva o tira (vai
  secar). A noite ao relento (`BestWarmthC`) conta o agasalho do cesto. Na entrevista o agasalho fica no cabide da
  porta: a peça de cima não pesa na chance (`InterviewFactor`; o que vai por baixo, sem camadas, não é modelado).

Medida (`Coat359Tests`, 14 d, sementes 275/11/280, acordados abaixo de 15 °C): agasalho fora de alcance
25,1/13,5/13,8% → 5,5/3,4/1,4% do tempo (a maior parte, molhado da chuva); vestido imundo 0 → 6,9/0/0,7%.

## Comprar: na loja ou pela internet
Faltou peça usável de um tipo (abaixo do `keep` contando as encomendadas, ou a criança que cresceu:
`outgrowYears`), o adulto em casa compra uma por dia, acima da reserva (`HomePlan.ReserveOf`; #362: guardada uma vez pela
casa, `HomePlan.AboveReserve`: o dinheiro da casa acima dela, até a carteira de quem compra):
- **Na loja** (`shop.store`): sai pela porta (fora do mapa, como a ida ao remédio da #321), chega pela
  caminhada, fica `stayMin`, compra no balcão (carteira → caixa, um item do estoque) e volta. Só sai com a
  loja aberta na chegada, sem turno antes da volta (+ `slackMin`) e sem a refeição da casa para começar.
  Sem dinheiro acima da reserva nem sai; a ida que volta sem comprar conta como a do dia (`LastBuyDay`): antes a
  aposentada sem dinheiro ia e voltava 25 a 27 vezes por dia e não parava em casa para lavar (#295, `ReadyMeal295Tests`).
- **Pela internet** (`shop.online`): paga a peça e o frete `fee` de casa; a peça chega `deliveryHours`
  depois e entra no guarda-roupa de quem precisava (`Wardrobe.Deliver`).
- Qual: o sorteio do dia (`OneShot`) contra `online.chance`; quem sorteou a loja e não tem como ir hoje
  (a loja não abre mais, a hora de deitar) encomenda; o corpo do jogador encomenda.

- **Reposição** (#298): o fornecedor repõe a roupa da loja (`Shopping.supply`, recurso 47 até 40 a cada 7 dias), pago ao tesouro da cidade.
- A ida ao mercado também é "sair": troca para a roupa de sair como no turno (`Wardrobe.Outing`).

## Quem lê a roupa
| Consumidor | Efeito |
|---|---|
| Higiene | suja: a necessidade `hygieneNeed` cai `dirtyHygieneFactor` vezes mais rápido (`Sweat`) |
| Laço | conversa com quem está de roupa suja/surrada soma `dirtyBond`/`shabbyBond` (`HomeLife.BondPenalty`) |
| Entrevista | a chance da vaga × (1 − `dirtyInterview`) × (1 − `shabbyInterview`) (`CareerWork.Apply`) |
| Humor | `fresh-clothes` (uso), `dirty-clothes`, `shabby-clothes`, `new-clothes`, `chilly` (estado `clothes: dirt|condition|chill`) |
| Frio do corpo | `chill` = graus que faltam da sensação (+ `indoorC` dentro de casa) + `warmthC` da peça vestida até `coldBelowC` (acordado, no mapa); a noite ao relento (`WeatherSystem.Exposure`) soma o agasalho que a pessoa tem |
| Contas | lavar à mão mede e corta com a água; a máquina, com a água e a luz (`BillUses` do catálogo da roupa) |

## Contrato para o cliente (aditivo)
`InteriorOccupant.outfit` = `{kind, name, color?, dirt, condition}` (dirt 0 limpa, 100 suja; nulo sem
o catálogo). A troca aparece como `usingUse: "dress"` no guarda-roupa (`model.kind: "wardrobe"`) e o
`kind` muda ao fim; o delta do interior manda o ocupante quando muda o tipo, a conservação ou passa
de suja. A máquina é `model.kind: "washer"` (o cliente sem modelo desenha a caixa `shape`).
O cliente pinta a camisa da figura com a cor da peça (recuo por `kind`), puxa para o pardo com a sujeira e desbota com a
conservação baixa (sutil); pijama sem chapéu; pose `dress` no guarda-roupa; modelos do guarda-roupa e da máquina (espuma no
visor enquanto lava). A ficha traz `outfit` ("Veste: roupa de casa · suja"); no sandbox (a casa desenhada na rua, sem
ocupantes) a figura do corpo e de quem mora com ele se veste pela ficha que o HUD já lê. Na rua, `NpcObservable.outfit`
(a mesma forma, sujeira e conservação em degraus de 10 para o delta não andar a cada minuto; o cliente arredonda igual).
Varal: a ficha de qualquer morador traz `clothesline` = `[{owner, kind, name, color?, readyMs}]`, as peças da casa que
ainda secam (a lavada na chuva já tem a hora × `rainFactor`; a que secou conta como guardada e sai). O cliente desenha um
varal de chão ao lado da máquina (sem ela, da pia ou do chuveiro) com as peças na cor de cada uma até `readyMs`.

## Crianças
A criança tem guarda-roupa como o adulto; quem compra é o adulto da casa (`boughtFor`/`orderedFor`).
Passados `outgrowYears` da compra a peça não serve mais e sai na troca (`outgrown`), o que leva à compra
(teste `Wardrobe316LifeTests` com uma criança acrescentada ao sandbox).
