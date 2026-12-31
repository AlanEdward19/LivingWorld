# Levar carga: gente, animal e carroça (#179)

> Ligado pelo bloco `Invention.Haul` do cenário (pede `Invention.Cargo`). Sem o bloco, o mundo e o hash são os de antes.
> Regras em `HaulRules`; motor em `Invention/Transport.cs`, `DraftHerd.cs`, `Economy/Supply/Freight.cs`.

## O que muda
- **Meios**: as costas, o veículo puxado por gente, o animal de carga e o veículo com animal. O veículo continua sendo peça inventada
  por composição (sem "carroça" no código): a sonda `PhysicsEvaluator.Pull` diz massa, quanto aguenta e quanto resiste.
- **Força**: N = F · v. A força que o piso pede é (rolar × piso × tempo + eixo + subida) × peso; quem puxa anda no passo que a potência
  dele deixa, até o folgado. O que cabe é o que se puxa no **pior** piso da rota; num trecho curto (10%) vale o esforço de um momento.
- **Sobe e desce** (#1221, só em mapa com `Relief`): a rota guarda quantos metros sobe e desce e em que parte dela. Na subida, quem puxa
  vence também o peso; na descida mais íngreme que o rolar, segura o carro com a mesma força. O trecho pior manda na carga que cabe. O animal de
  carga sobe a carga e o próprio corpo.
- **Rota de quem leva carga** (#1221): procuram-se uma vez por par de lugares uma volta menos íngreme pelo campo e outra pela rua; quem leva carga
  toma a que entrega em menos tempo, e o corpo anda por ela. Um metro de subida vale 18 m de chão plano nessa busca, e um de descida 9 (escolha
  nossa: só diz onde procurar; quem decide é o tempo da ida). Leve ou vazio, vai pelo caminho de sempre.
- **Piso**: aberto, trilha, terra, cascalho e pedra, contados na rota de verdade. A chuva multiplica o rolar no piso mole; a neve, em
  todos, e o patim desliza melhor nela.
- **Vau**: a fundura sai da distância até a margem (o mapa não guarda profundidade). Carroça até 0,6 m, animal até 1,2 m.
- **Carrinho de uma roda**: fica de pé nas mãos de quem empurra, até o peso que elas equilibram.
- **Escolha**: quem sai para comprar, buscar água, espólio, material de obra ou frete leva o meio de menor tempo total: idas inteiras ×
  (ida vazia + volta carregada + arreio). Pouco vai nas costas; muito, no carro; sem estrada, no burro.
- **Peso da compra**: a comida segue entrando na despensa na banca (como antes), mas o peso dela alonga a volta e gasta o veículo.
- **Ceifa e material**: levar é 25% do trabalho; o meio da casa encurta essa parte.
- **Calçar**: o ganho da decisão de calçar soma o que as casas com veículo poupam no piso novo.

## Rebanho
Cada cidade tem um pasto comum finito, com crescimento logístico, parado com neve ou chão gelado. O rebanho come; faltando capim emagrece,
deixa de trabalhar, não cruza e morre. O filhote só obedece depois de domado por quem na casa sabe lidar com animal; o saber se aprende
lidando e passa a quem mora junto. A casa com adultos demais vende a quem não tem. Eventos: nascimento, morte (com causa) e venda.

Os limiares e as taxas (corpo que trabalha e que cruza, ração que mantém, velhice, doma, ensino, preço do não domado) são dado do bloco:
`HaulRules`, um campo com sua unidade para cada um. Fora da faixa, o cenário não abre e o erro diz o campo.

## Frete
O insumo de uma oficina (ou o material da cidade) só chega se um empregado do comprador, ou de quem vende, for buscar. Ele paga e pega na
banca, e entrega na volta; no caminho a carga está nas mãos dele e na conta do mundo. Sem portador, nada chega. `Freight: false` volta ao
insumo que muda de estoque sozinho.
Para a obra da cidade, a banca sem empregado não para a compra: a cidade chama um morador adulto (antes quem não tem emprego) e paga o
jornal das horas de ida e volta. Sem isso a serraria sem gente não vendia, e sem vender não chamava gente (4 de 20 sementes com gente nas duas em 90 dias; agora, 18 ou mais).

A cidade reparte a encomenda entre até `FreightCarriers` portadores. Quem está na estrada com o frete segue até chegar, mesmo depois do turno;
só larga com fome ou sede à beira da morte. Sem isso a ida de 9 a 14 h nunca acabava, e a cidade longe da pedreira não fazia casa.

**A carga não prende ninguém** (#1228): quem sai de casa para a fonte, a feira ou outra coisa deixa ali o material da obra ou o insumo do
frete, e o retoma quando sai para o trabalho. O que ficou em casa segue na conta do mundo e é de quem o levava, mas não pesa nem ocupa; o lote e a
oficina o esperam. Obra da fila que acaba devolve ao largo a carga de quem estava no caminho. `CargoRules.SetsLoadDown: false` volta ao jeito de antes.
Quem troca de casa sai com a carga nas mãos, se está lá e elas estão livres; senão ela fica na despensa (ou no largo, se ninguém mais mora
ali), e a viagem que a esperava acaba. O corpo que um jogador conduz pega a carga ao sair de casa e a leva para onde for: quem escolhe é ele.
Quem tira um dia para cuidar de alguém (#151) segue na turma, e a carga espera em casa. A parida, que não sai por duas semanas, deixa a
turma: a carga dela volta ao largo (ou à despensa) e outro a busca. Quem largou o trabalho pesado ou está de resguardo não é chamado para o frete.

## Desgaste
Cada viagem gasta da vida do veículo t·km ÷ `WearTonKm`, mais no piso áspero. Quem na casa sabe fazer o design (ou alguém da cidade, pago)
conserta com material e horas; o que o tempo gastou não volta.

## Na ficha do objeto
`GET /entities/object/{id}` traz `state.reading`. Qualquer um vê a ideia geral: se a peça leva menos, o mesmo ou mais do que uma pessoa nas costas
(`FootCarryKg`) e se está em bom estado, gasta ou quase quebrando (os terços da vida de uma peça daquele material e qualidade). Quem a leva, é da
casa dona ou a fez e a tem à venda vê peso, carga máxima e quanto resta de vida: o cliente diz quem olha em `?playerId=`, com o token da sessão.
Sem o bloco `Haul`, o campo não vem; nem para a peça que voa (#178).

## Números e fontes
| Dado | Valor | Fonte |
|---|---|---|
| Rolar por piso (terra = 1) | lama 3, terra fofa 1,5, macadame 0,5 | Baker, *Roads and Pavements*: o mesmo cavalo puxa 1000, 2000, 3000 e 6000 lb |
| Lamaçal 4, trilha 1,2, cascalho 0,7 | entre os vizinhos | interpolação nossa |
| Força do boi 11%, do burro 13% do peso | FAO (Inns): bovinos 10–12%, equídeos 12–14% | https://www.fao.org/4/W0613T/w0613T0g.htm |
| Passo do boi puxando 0,65 m/s | 2,0–2,9 km/h | CEEMAT 1972, citação secundária: **precisa de conferência** |
| Força de gente 175 N a 0,6 m/s | 105 W | `HumanPullN` já usado; potência sustentada, **precisa de conferência** |
| Subida: 1 h a cada 600 m | regra de Naismith | já é o custo de altitude do mapa |
| Lombo do burro 50 kg (~30% do peso) | sem fonte achada | **precisa de conferência** |
| Pasto 2500 kg/ha, vida 1500 t·km, conserto 30%, ceifa 25% | ordem de grandeza | escolha nossa, dado do cenário |

## O que fica de fora
Animação dos animais (#816) e furto de animal (#164). A comida comprada não viaja como carga física, só o peso dela.

## Como medir
`LW_PROVISION=+cargo+haul` no `demography-report`; `LW_MEASURE_HAUL=1` no `compare-simulation-cost.sh`; linha `invencao meios` do relatório.
Relacionados: [carga](invention-cargo.md) · [por terra](invention-land.md) · [invenção](invention.md).
