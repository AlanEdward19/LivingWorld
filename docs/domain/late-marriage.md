# Casar tarde, servir antes e ficar solteiro (#192)

No noroeste europeu pré-industrial o casal novo montava casa própria. Por isso casava tarde, muitos serviam anos em casa
alheia antes, e uma parte nunca casava. Era o freio que segurava a natalidade. No motor nada disso é cota nem teto: cada um
decide pelo que quer e pelo que tem. Complementa [population-pressure.md](population-pressure.md) (terra e meios).

## O que cada um pesa
Tudo em `MarriageCustom` (`FamilyRules.Marriage`; nulo = desligado, mundo idêntico ao de antes). Motor: `MarriageMeans`.
- **Idade usual** (`UsualAgeWomen`, `UsualAgeMen`): antes dela a vontade de casar cai na proporção do que falta desde a
  maioridade (`AgeNormWeight`). O impulsivo repara menos.
- **Gosto por companhia** (`SingleLifeWeight`): o pouco extrovertido e pouco agradável quer menos se casar, em qualquer idade.
  O celibato definitivo sai daqui e de quem nunca juntou casa e renda.
- **Renda** (`Income`): um dos dois trabalha, ou já chefia casa própria.
- **Casa** (`OwnHome`): a que um dos dois chefia, uma vaga na cidade, ou o que a obra custa (as horas de trabalho e de material
  de `StreetRules`, pagas ao jornal do mundo). A obra em si é a do AD-184, com tempo, material e braço reais.
- **Enxoval** (`SetupMonths`): meses de gasto de uma casa de dois.
- **Dote** (`DowryShare`, `DowryReserveMonths`): no casamento os pais põem o enxoval, até o que montar casa custa, só do que têm
  acima da reserva da casa deles. A moeda muda de mão, nenhuma é criada (`DowryPaid`).
- **Dote da cidade** (`TownDowryShare`; 0 = nenhum, o padrão): se a bolsa dos dois e a dos pais não chegam, o cofre da cidade completa
  o que falta, até essa parte do que tem acima de `DowryReserveMonths` meses de gasto dos moradores (`AidGiven`, motivo `dowry`).
  Irmandades e Misericórdias dotavam moças pobres na Itália e em Portugal; a parte é escolha, sem fonte medida (#141).
- **Ano ruim** (`LeanYearWeight`): o celeiro comum curto tira vontade de casar. Ver "O estoque comum".

O casal que se quer mas ainda não pode espera prometido até `BetrothalMonths`; depois desiste (`CourtshipRejected`, `SemMeios` ou
`NaoQuerCasar`). A gravidez que obriga a casar passa por cima, como antes (AD-139).

## Serviço em casa alheia
`ServiceSystem` (mensal; a contratação é uma feira por ano, antes do namoro). O jovem solteiro que a casa cheia, a falta de
trabalho ou o temperamento empurram procura uma casa que precise de braço (criança pequena, velho, nenhum filho crescido) e que
possa pagar. Entre as que podem, escolhe pela precisão e pelo afeto a quem manda nela.
- Muda-se para lá de verdade: dorme, come da despensa e anda a partir dela. A bolsa dele não é a da casa.
- Contrato de um ano: enquanto vale, não namora. Na virada recebe a soldada e decide se fica preso mais um ano ou se dá aviso,
  o que faz quando já juntou metade do que montar casa pede.
- Volta para a casa de origem (ou a de um parente) se a casa acaba, muda de cidade ou não paga, se engravida, se os irmãos
  pequenos ficaram sós, ou aos `LeaveAge` anos. Quem casa sai da casa dele, não da do patrão. Quem morre servindo recebe o que
  lhe devem (vai aos herdeiros). O personagem de um jogador nunca é mandado a servir, nem com o dono ausente.
- Consequências: menos bocas na casa cheia, braço na casa que falta, irmãos criados separados, moeda para o casamento, laço entre
  as famílias, lembrança de quem serviu e linha no diário.

## Declarar no cenário
O costume é de cada época e lugar: **sem o bloco, o mundo não tem costume nenhum**. No bloco declarado, o campo ausente fica com o
valor do noroeste europeu; cultura sem costume próprio usa o comum; erro cita o campo. `"Service": null` = os jovens ficam em casa;
`"OwnHome": false` = o casal mora com os pais. Pacotes também podem mexer nele. Exemplos e fontes por época:
[marriage-by-period.md](marriage-by-period.md).

```json
"Marriage": {
  "Common": { "UsualAgeWomen": 25, "UsualAgeMen": 27 },
  "Cultures": [ { "Culture": 2, "UsualAgeWomen": 17, "OwnHome": false, "Service": null } ]
}
```

## Fontes e confiança
| Número | Fonte | Confiança |
|---|---|---|
| Natalidade 30–40‰ | Wrigley e Schofield 1981 (Inglaterra) | alta; citada na #192 |
| Mulher casa a ~25 anos, desvio de ~6 | Flinn 1981, 54 estudos de aldeia, via Levine | alta |
| Mediana de 22,8 (mulher) e 25,5 (homem) | Licenças de Canterbury, 1619–1660 | média: uma diocese |
| Nunca casam: ~10%; menos de 10% a quase 20% na Inglaterra | Levine; Cressy | média: varia por século |
| ~60% dos 15 aos 24 anos em serviço | Kussmaul 1981, via Cambridge Group | média: lida em resumo |
| Contrato anual com cama e comida | Kussmaul 1981 | alta |

**Escolha do modelo, sem fonte medida**: `AgeNormWeight`, `SingleLifeWeight`, `SetupMonths`, `DowryShare`, `TownDowryShare`,
`DowryReserveMonths`, `BetrothalMonths`, `LeanYearWeight`, `Leaning`, `WageShare`, `MaxPerHouse` e a precisão de braço de cada casa.

## Medida
Vila padrão, 20 sementes × 100 anos (antes → com o costume): natalidade 44,3 → **38,2‰**; mortalidade 31,1 → 32,1‰; vida ao nascer
32,3 → 31,4 anos; vivos no fim 191,7 → 151,2, nenhuma extinta; mediana da mulher 18,2 → **22,2** anos; nunca casadas aos 50
0,1 → **7,2%** (homens 0,5 → 13,1%). Dos 15 aos 24 anos, 59,4% em serviço.

Quanto cada freio tira (pareado, 8 sementes × 60 anos: natalidade com tudo ligado sobre a de sem aquele freio, IC90):

| Sem o freio | Natalidade | Casamentos | 1º casamento da mulher (mediana) |
|---|---|---|---|
| Todo o costume | 0,807 [0,746; 0,867] | 0,882 | 17,1 (ligado: 21,9) |
| Idade usual | 0,839 [0,783; 0,892] | 0,972 | 18,0 |
| Gosto por companhia | 0,891 [0,833; 0,949] | 0,845 | 21,0; ninguém fica solteiro |
| Casa; renda; enxoval; dote (um por vez) | 0,997; 0,999; 1,002; 1,008 | 0,995 a 1,024 | 21,9 |
| Serviço | 1,045 [0,981; 1,114] | 1,070 | 22,2 |

Nos primeiros 60 anos a vila tem terra e casa vagas, e quem espera a idade já juntou o que precisa: casa e renda quase não
seguram. Elas pesam quando a terra encurta: os pares recusados por falta de meios vão de 22 (anos 30) a 720 por década (anos 90),
e a idade média da mulher sobe de 21,9 para 24,8. O serviço aumenta os casamentos: é nele que o jovem junta o enxoval.

## O estoque comum
O freio pelo celeiro (`LeanYearWeight`) fica **em 0**. Com 0,5, pareado como acima: natalidade 1,3% menor [0; 3,4%], mortalidade que não cai
(1,04 [1,00; 1,12]), 121 vivos no fim em vez de 131 e uma semente abaixo de 50 pessoas. Custa gente e não poupa vida, porque o ano
ruim já adia o casamento pela bolsa vazia. O dado segue disponível por cultura.
