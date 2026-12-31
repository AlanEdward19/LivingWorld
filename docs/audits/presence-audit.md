# Inventário de presença (#68, passo 0)

Que sistemas mudam moeda, bem, casa, emprego, dono, vínculo ou dívida entre duas partes, e se as duas estão no mesmo
lugar quando isso acontece. Feito em 2026-12-23 por leitura do código (`CreditWallet`, `DebitWallet`, `Deposit`,
`Withdraw`, `Hire`, `Fire`, `JoinHousehold`, `Treasury`) e pela falta de `CurrentLocation` no sistema.

- **exige encontro**: muda de mãos à distância hoje; tem de virar encontro.
- **já presencial**: as duas partes (ou a pessoa e o lugar) estão juntas.
- **exceção**: não há uma segunda pessoa, ou a morte e a natureza decidem.

## Exige encontro
| Mecânica | Onde | Como é hoje | Fatia |
| --- | --- | --- | --- |
| Compra na banca | `BehaviorDecisionSystem.Effects.cs` `TryApplyBuy` | o comprador anda até lá; paga mesmo sem ninguém no balcão | 1 |
| Salário | `Economy/Labor/WagePaymentSystem.cs` | no mês, a moeda chega à carteira onde a pessoa estiver | 2 |
| Retirada do dono, cota do sócio | `OwnerDrawSystem.cs`, `Venture/VentureShares.cs` | no mês, à distância | 2 |
| Aluguel e despejo | `Cities/LodgingSystem.cs` | cobra e despeja no mês, sem ninguém ir à porta | 3 |
| Contratação e demissão | `Economy/Labor/EmploymentSystem.cs` | pareia vaga e pessoa no dia, sem conversa | 4 |
| Troca de ofício | `BehaviorDecisionSystem.Profession.cs` | sai de um emprego e entra no outro na decisão | 4 |
| Ajuda em comida e moeda | `Population/Family/MutualAidSystem.cs` `RelieveHousehold` | sai de uma despensa e entra na outra à meia-noite | 5 |
| Socorro do vizinho | idem, `NeighboursFeed` | idem | 5 |
| Esmola da cidade | idem, `GiveAlms`, `GiveRationedAlms` | do caixa da cidade à carteira | 5 |
| Ajuda em água | idem, `RelieveWater`; `WaterFetch.NeighbourWatersChild`, `SickGetsWaterBrought` | depósito direto | 5 (#202, **feito com a regra ligada**) |
| Pensão depois da separação | `Population/Family/SeparationSupport.cs` | moeda e comida no mês | 5 |
| Insumo entre oficinas | `Economy/Supply/InputSupplySystem.cs` | estoque e moeda no dia, sem quem leve | 6 |
| Tutoria, casa e escola | `Skills/SkillTeachingSystem.cs` `GainFromTutoring`, `GainFromHousehold`, `GainFromSchool` | rende sem os dois juntos (só a observação olha a célula) | 7 |
| Namoro e pedido | `Population/Family/CourtshipSystem.cs` | sorteio por ano, casamento agendado | 8 |
| Furto de casa, banca e celeiro | `Crime/Theft.cs` | o alvo longe pesa menos, mas o ladrão não anda até ele | #164 |
| Denúncia e julgamento | `Crime/Justice.cs` `TryReport`, `Try`, `Spread` | testemunha e boato sem ninguém andar | 9 |
| Herança | `Population/Lifecycle/EstateSystem.cs` `Settle` | carteira e despensa aos herdeiros na hora da morte | 10 |
| Empréstimo, parcela, penhor | `Economy/Credit/Lending.cs`, `CreditSystem.cs`, `Debts.cs` | no mês, à distância | 11 |
| Aporte e sócio | `Economy/Venture/VentureCapital.cs`, `VentureFounding.cs` | na abertura, à distância | 11 |
| Mudança do órfão | `Population/Family/OrphanCareSystem.cs` `Move` | a casa troca antes de alguém buscá-lo | 5 |

## Já presencial
| Mecânica | Onde | Por quê |
| --- | --- | --- |
| Água da própria casa | `Economy/Supply/WaterFetch.cs` | alguém vai, enche e volta com o peso (AD-185) |
| Espólio no caminho | `Invention/Leavings.cs` | recolhe quem chega à célula (AD-168) |
| Carga pessoal | `Invention/PersonalCarry.cs` | só entra e sai da despensa em casa |
| Briga, bolso alheio e testemunha | `Crime/Violence.cs`, `Theft.cs` | vítima e testemunha são da mesma célula; o que vem depois está na fatia 9 |
| Sequestro | `Crime/Kidnapping.cs` | o preso fica na célula do cativeiro |
| Conversa, boato, observação de ofício | `RelationshipSystem`, `SkillTeachingSystem` | grupo na mesma célula |
| Diária da hospedagem | `Cities/GuestLodging.cs` | paga quem dormiu no prédio (falta quem receba: fatia 1) |
| Compra da casa no sandbox | `Objects/Groceries.cs`, `HomeFreight.cs`, `HomeRepair.cs` | viagem, balcão, conserto com a pessoa em casa |
| Material da obra | `Cities/Works/WorkHaul.cs`, `WorkMaterial.cs` | cada carga é uma ida (AD-194) |
| Turno e chamado do ofício | `Careers/CareerWork.cs`, `OutsideCall.cs` | o corpo sai e volta |

## Exceções
| Mecânica | Por quê |
| --- | --- |
| Quem mora junto (`ShareWithinHousehold`, casamento, pote dividido) | a mesma casa é o mesmo lugar; o ajuste do dia resume conversas |
| Safra, processo, produção, pesca, água da natureza | uma pessoa e um lugar, sem segunda parte |
| Fim do vínculo pela morte, sumiço ou falência | não há com quem falar; a notícia corre depois |
| Imposto e caixa da cidade (`EstateSystem.PayCity`) | sem governo com pessoas (#117), a cidade não tem quem receba |
| Poder extraordinário, autoria, jogador | ordem de fora do mundo, ou magia que age à distância por definição |
| Povoado novo, semeadura do cenário | estado inicial |

## Como um encontro funciona
1. O sistema que antes transferia só **marca** uma ida: quem vai, a quem, o quê, até quando (`EncounterLedger`).
2. A ida aparece na decisão da hora de quem vai, junto das necessidades e do turno: a comum espera o tempo livre; a
   urgente e a já começada passam à frente. Nenhuma ação nova por mecânica: é uma viagem.
3. O que se leva sai da despensa ou da fonte e pesa nas mãos. Morreu no caminho, vira espólio ali.
4. Com as duas partes na mesma célula, a coisa muda de mãos e o evento é gravado. Sem ninguém, volta e tenta depois.
5. Passou do prazo, acaba sem efeito. Não há segunda via à distância.

O livro tem índice por quem vai e por quem espera; nenhuma decisão procura a outra parte varrendo o mundo. Tudo fica
atrás do bloco opcional `Presence` do cenário: sem ele, o mundo e o hash são os de antes.
