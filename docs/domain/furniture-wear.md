# Móveis que gastam e quebram pelo uso e pelo tempo ligado (#424 AD-331, #428 AD-359)

> Para humanos. Código: `FurnitureWear`, `WearLoader` (Simulation/Objects), `Wear.cs` (Domain/Objects). Cliente: `render/home_wear_marks.gd`.
> Dado: bloco `Wear` de `scenarios/catalog/home-life.json` (e o momento `cold-shower` de `moods.json`). Sem o bloco nada muda.

## O que é
Até a #299 só a geladeira e o freezer quebravam (o sorteio do dia, #298; saiu na #428: agora gastam pelas horas gelando). O desejo `better-stove` dizia "o fogão já cansou" sem
estado nenhum por trás. Agora cada objeto do dado tem uma **vida em horas de uso**: cada hora de uso soma, a peça fica **gasta**
a partir de `wornAt` e a chance de **quebrar** sobe com o desgaste. A mesma regra para o jogador e o NPC (o uso é o mesmo caminho).

## Desgaste (`Wear.items[]`)
- `{object, name, uses, sleep?, lifeHours, wornAt, breakPerHour, startAge, worn?, broken?, repair?}`. `name` é a parte que gasta
  (o texto do aviso: "a resistência do chuveiro"); `uses` são os usos que gastam; `sleep` soma também a noite na cama.
- Onde soma: a fatia do uso (`ObjectUsage.Slice` e o `Stop` do uso interrompido) soma as horas da fatia; a noite, de hora em hora,
  soma uma hora por morador dormindo na melhor cama da casa (a mesma do fator da noite, `BedQuality.BestBed`).
- Desgaste = horas gastas ÷ `lifeHours`. Quebra: por fatia, chance `breakPerHour × desgaste² × horas` (sorteio
  `OneShot("wear-break-prédio-peça-instante")`): pouco provável nova, quase certa depois do fim da vida.
- **Idade de partida**: a peça da mobília de origem já veio usada, de 0 a `startAge` vidas (sorteio fixo `wear-age-prédio-peça`,
  função pura: a peça nunca usada não grava nada). A comprada chega nova. O banheiro e a pia vão até 1,2 vida (a idade média das peças
  em uso numa população é ~0,6 da vida); o fogão, o sofá e a cama até 0,5 (a casa foi mobiliada há poucos anos).
- **Tempo ligado** (#428, `run`): `lit` soma uma hora por hora em que a luminária está acesa (`world.Lights`); `on` soma por hora
  em que a peça de guarda gela (`Spoilage.storage`, parada quando quebrada). O loader recusa `run` em objeto sem luz / sem guarda.
- Estado guardado na conta da casa (`HouseFood.Wear`: prédio, peça, objeto, horas; ordenado), no snapshot e no hash. A peça que
  sai de casa sai do registro (passada da hora).

## O que muda de verdade (`worn`, `broken`: `WearEffect`)
- `rate`: o que o uso sobe (o sofá gasto, 0,8 da diversão; o colchão gasto, 0,9 do fator da noite em `BedQuality`).
- `slow`: o tempo do uso (o fogão gasto, 1,3; o chuveiro queimado, 0,5: o banho frio é rápido e limpa menos).
- `block`: o uso é recusado com o motivo (`texts.blocked`: "Fogão quebrado: espera o conserto"); a escolha passa à próxima opção.
- `moment`: o momento do humor no fim do uso (gatilho `wear`; `cold-shower` "Banho frio", −3).
- `leakPerHour`: horas medidas por hora na conta que mede os usos da peça (a torneira que pinga, a descarga que vaza: a conta de água).

## Lâmpada queimada e o cômodo escuro (#428)
- Queimou acesa: apaga na hora; o interruptor (`on`) é recusado ("troque a lâmpada") e a luz automática acende outra luminária do
  cômodo, se houver. Sem nenhuma boa, o cômodo fica escuro: `AutoLight.dark` (`uses`, `weight` 0,25) baixa o peso do passatempo que
  pede luz (ler, estudar, procurar vaga, o sofá) nesse cômodo à noite, e a pessoa vai para a TV ou outro cômodo.
- A troca é da casa, sem técnico: o item de `Repair` da lâmpada (`minSkill 0`, `fail 0`, `resource 62`, pose `switch`) manda um
  adulto ao mercado comprar a lâmpada (2 moedas, o mercado repõe 12 por semana) e trocar em 5 minutos.
- Máquina de lavar (fragmento `Wear`/`Repair` de `clothes.json`, `"fragment": true`) e TV gastam pelo uso; quebradas, a roupa vai
  para o tanque e a TV sai do sorteio (`FreePiece` pula peça recusada).

## Conserto e troca
- Quebrada, a peça entra na lista de conserto da casa (`HouseFood.Broken`, com `Piece`), a mesma da geladeira: o conserto chega
  `repair.hours` depois e a casa paga `repair.cost` (carteiras em ordem de id) à loja que vende a peça; sem dinheiro, espera.
  Pago, o desgaste volta a `repair.to` (a resistência nova é nova; o fogão consertado segue velho, 0,6). Avisos `wear-broke`, `wear-fixed`.
- A troca é a cláusula `broken` dos desejos (#299): `broken-stove` (conserto 30 de um fogão de 35). A loja não recompra a quebrada.
- A cláusula nova `worn` (`FurnitureLack`): a fração gasta da peça mais gasta do objeto. `better-stove` pede `worn stove above 0,6`
  (o motivo "o fogão já cansou" é o estado do fogão); `torn-sofa` troca o sofá acima de 0,85.

## Dados (vida em horas do uso que o sandbox mede)
| Peça | Vida (h) | Uso no sandbox | Quebra | Efeito | Conserto |
|---|---|---|---|---|---|
| resistência do chuveiro | 90 | ~0,2 h/dia (casal): ~1 ano | 0,022/h | banho frio e rápido | 8 moedas, 18 h |
| vedação da torneira | 500 | ~0,8 h/dia: ~1,7 ano | 0,004/h | pinga na conta (0,005 h/h) | 4, 24 h |
| reparo da descarga | 600 | ~0,4 h/dia: ~4 anos | 0,0033/h | vaza na conta (0,015 h/h) | 6, 24 h |
| fogão / profissional | 900 / 1300 | ~0,2 h/dia: ~12 anos | 0,0017/h | gasto 1,3× mais lento; quebrado não cozinha | 30 / 60, 48 h |
| sofá | 15000 | ~6 h/dia: ~7 anos | — | gasto distrai 0,8 | — |
| colchão | 50000 (pessoa-hora) | ~15 h/dia: ~9 anos | — | gasto descansa 0,9 | — |
| lâmpada (abajur, luminária) | 750 acesa | ~9 h/dia (casa): ~1 ano | 0,0028/h | apaga, cômodo escuro | lâmpada 2, 5 min |
| geladeira / freezer | 120000 ligada | 24 h/dia: ~14 anos | 0,0000375/h | para de gelar | 60, 30 h |
| TV / máquina de lavar | 20000 / 650 de uso | ~2 h/dia / ~0,4 h/dia: ~4 anos | 0,000104 / 0,0032 | não liga | 40 / 35 |

## Para o cliente (contrato, aditivo)
- `CareerView.food.account.wear` (nulo sem peça gasta): `[{piece, object, name, wear, worn, broken}]`; a quebrada também em `account.broken`.
- `render/home_wear_marks.gd`: a peça quebrada ganha a etiqueta laranja do conserto e não solta o efeito do uso (o chuveiro queimado não
  solta vapor). Por modelo (#428, meta `model_kind`): sofá gasto rasgado (espuma à mostra), cama afundada, os outros manchas; fogão
  quebrado de bocas frias (fuligem), lâmpada queimada escura. O painel O diz a parte quebrada pelo nome e "O fogão: gasto, 72% da vida já usada".
- Nenhuma pose nova: o banho frio usa a mesma pose do banho. Passo de captura: `wearlook:<índice>[,broken]`.

## Medida (60 dias, sementes 275/11/280)
Antes: nenhum móvel além da geladeira gastava. Depois: o uso gasta ~4,4 mil horas de vida por semente (o controle sem uso: 0); quebras
pelo uso 0/2/2 (as resistências do chuveiro), as 4 consertadas e pagas pela própria casa (8 moedas cada). `FurnitureWear424Tests`.
#428, 60 dias, sementes 7/11/99/275/5/42/123/280: ~1060 h de luz acesa por semente; antes 0 lâmpadas queimadas, depois 0/1/3/1/1/1/2/1
(a esperança é ~1,4 por semente), todas trocadas pela casa (2 moedas cada); controle sem luz: 0. `LampBurnout428Tests`.

## Pendências
- Feito em #427: quem conserta é uma pessoa (o morador que sabe, ou o ofício chamado); o prazo fica para quando ninguém sabe. Ver [repair-by-person](repair-by-person.md).
- Feito em #428: lâmpadas, geladeira/freezer/TV/máquina pelo tempo ligado ou de uso, e o visual por modelo.
- O fogão, o sofá e a cama partem com até 0,5 da vida (abaixo de `wornAt`): `better-stove` e `torn-sofa` são raros nos primeiros meses, como deve ser.
