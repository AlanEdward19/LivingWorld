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
  pequenos ficaram sós, ou aos `LeaveAge` anos. Quem casa sai da casa dele, não da do patrão.
- Consequências: menos bocas na casa cheia, braço na casa que falta, irmãos criados separados, moeda para o casamento, laço entre
  as famílias, lembrança de quem serviu e linha no diário.

## Declarar no cenário
Bloco opcional; cultura sem costume próprio usa o comum, e erro cita o campo. `"Service": null` = os jovens ficam em casa;
`"OwnHome": false` = o casal mora com os pais; `"Enabled": false` = sem costume nenhum.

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

**Escolha do modelo, sem fonte medida**: `AgeNormWeight`, `SingleLifeWeight`, `SetupMonths`, `DowryShare`, `DowryReserveMonths`,
`BetrothalMonths`, `LeanYearWeight`, `Leaning`, `WageShare`, `MaxPerHouse` e a precisão de braço de cada casa.
