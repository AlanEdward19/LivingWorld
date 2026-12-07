# Roupa como estado (#316)

Cada pessoa tem um **guarda-roupa** (`Npc.Wardrobe`): peças de um tipo (casa, trabalho, uniforme, sair,
pijama, agasalho), cada uma com **sujeira** e **conservação**, e um lugar (guarda-roupa, vestida, cesto,
varal). Tudo em dado: o bloco `Clothes` de `scenarios/catalog/clothes.json` (com o guarda-roupa e a
máquina de lavar); o sandbox o liga em `CatalogExtends`. Sem o bloco, `Wardrobe` é nulo e nada roda.
Decisão: [ADR-0058](../adr/ADR-0058-roupa-como-estado.md).

## Sujeira e desgaste preguiçosos
- Sujeira = horas vestida desde a lavagem ÷ `cleanHours` do tipo (1 = suja). Nunca escrita por tick:
  sai de `WornMs` e do relógio na leitura (`Wardrobe.Dirt`).
- Conservação (100 = nova) só cai na lavagem (`wearPerWash` × 0,75–1,25, sorteio `OneShot`); abaixo
  de `wornOutBelow` a peça se desfaz na lavagem.

## Trocar de roupa é um uso
O uso `dress` do guarda-roupa (4 min, `ObjectUsage`). O motivo de agora (`Wardrobe.Wanted`):
dormindo ou na hora de deitar → pijama; no turno e nos `shiftLeadMin` antes de sair → a roupa do
cargo (`careers`: o vigia de uniforme, que o empregador dá: `issued`); frio (`ApparentC` < `coldBelowC`,
só tira acima de `coldBelowC + coldMarginC`) → agasalho; senão a de casa. Depois do banho
(`freshAfter`) a troca entra na frente da fila. Falta o tipo → `fallback` (um substituto aceito não é
trocado por outro). A troca é por vontade: a campainha, a conversa e o comando do jogador a interrompem. Saindo para o turno com a roupa errada, troca às pressas (`hurried`, sem o tempo).
A peça tirada volta ao guarda-roupa (veste de novo depois) ou vai ao cesto a partir de `hamperAt`.

## Lavar, secar, comprar
- O passatempo `laundry` (tipo novo no `DayPlan`) vale com o cesto da casa em `min` peças: usa a
  máquina (`laundry`, 12 peças) ou, sem ela, o tanque da pia (`handwash`, 5). A peça vai ao varal e
  volta `dryHours` depois (× `rainFactor` se chove no tempo do motor).
- Faltou peça usável de um tipo (abaixo do `keep`, ou a criança que cresceu: `outgrowYears`), o adulto
  em casa compra uma por dia na loja do bairro (`shop`: o tipo de local com o recurso no estoque, aberta
  pelo horário do cargo): o preço do local vai da carteira ao caixa e um item sai do estoque. Passa da
  reserva do plano do dia (`HomePlan.ReserveOf`).

## Quem lê a roupa
| Consumidor | Efeito |
|---|---|
| Higiene | suja: a necessidade `hygieneNeed` cai `dirtyHygieneFactor` vezes mais rápido (`Sweat`, de hora em hora e na troca) |
| Laço | conversa com quem está de roupa suja/surrada soma `dirtyBond`/`shabbyBond` (`HomeLife.BondPenalty`) |
| Entrevista | a chance da vaga × (1 − `dirtyInterview`) × (1 − `shabbyInterview`) (`CareerWork.Apply`) |
| Humor | momentos `fresh-clothes` (uso), `dirty-clothes`, `shabby-clothes`, `new-clothes` (estado `clothes: dirt|condition`) |

## Contrato para o cliente (aditivo)
`InteriorOccupant.outfit` = `{kind, name, color?, dirt, condition}` (dirt 0 limpa, 100 suja; nulo sem
o catálogo). A troca aparece como `usingUse: "dress"` no guarda-roupa (`model.kind: "wardrobe"`) e o
`kind` muda ao fim; o delta do interior manda o ocupante quando muda o tipo, a conservação ou passa
de suja. A máquina é `model.kind: "washer"` (o cliente sem modelo desenha a caixa `shape`).

## Limites
A compra é feita de casa (sem a ida à loja, como as metas de móvel); a visita não troca para "sair";
o frio do corpo (#189) não lê o agasalho; sem dados de criança no sandbox.
