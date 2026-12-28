# Números do cérebro (#185)

> Como o cérebro usa cada um: [brain.md](brain.md). Todos são dado do cenário, no bloco `Rules.Brain`
> ([scenario-rules.md](scenario-rules.md)); sem o bloco, vale o padrão da tabela e o mundo é o de sempre.

**Nenhum destes números tem fonte de comportamento humano.** Foram escolhidos por engenharia (AD-160 e AD-160b) e estão
aqui como **escolha de modelo**. A faixa é a que se pretende testar, também por escolha; **a varredura ainda não rodou**,
então a coluna de efeito está vazia de propósito e nenhum valor mudou.

| Número | Padrão | O que é | Origem | Faixa a testar | Efeito medido | Confiança |
|---|---|---|---|---|---|---|
| `CriticalNeed` | 30 | fome ou sede (0–100) em que o corpo decide sozinho | escolha | 20–40 | não medido | baixa |
| `LeisureNeedFloor` | 50 | fome e sede mínimas para o tempo livre sair da rotina | escolha | 40–70 | não medido | baixa |
| `PantryDayValue` | 20 | pontos por dia de comida e água na despensa | escolha: a despensa vale mais que a moeda | 10–40 | não medido | baixa |
| `MoneyDayValue` | 10 | pontos por dia de comida que a moeda compra | escolha: idem | 5–20 | não medido | baixa |
| `ValueHorizonDays` | 4 | dias de reserva que ainda contam | escolha | 2–10 | não medido | baixa |
| `WageHoursPerMonth` | 270 | horas por que se divide o salário do mês | escolha: 9 h em 30 dias | 170–300 | não medido | baixa |
| `GainStep` | 20 | degrau do ganho, em milésimos | escolha: bytes do mundo salvo | 1–50 | não medido | baixa |
| `MeanStep` | 16 | degrau da expectativa, em pontos | escolha: bytes do mundo salvo | 1–32 | não medido | baixa |
| `LearningPerPoint` | 0,05 | quanto cada ponto de surpresa muda o ganho | escolha: bytes do mundo salvo | 0,02–0,1 | não medido | baixa |

## Arredondamento da participação
A participação de cada grupo na escolha é guardada em 6 bits (`BrainState.Pending`): resolução de 1/31. `ExactShares` faz
o NPC aprender com os milésimos exatos, só para o experimento: não é campo de cenário nem vai para o mundo salvo.
O experimento também não rodou.

## Como medir
O relatório de demografia aceita um nome de `BrainRules.Variant` ou `Campo=número`, lido pelo mesmo caminho do cenário:

```bash
LW_BRAIN=1 LW_BRAIN_VARIANT="PantryDayValue=40" bash scripts/demography-report.sh
```

Sem `LW_BRAIN=1` a variante é ignorada. `ExactShares=1` liga a participação exata. O relatório traz `variedade` (o quanto o dia difere entre adultos do mesmo
ofício no último mês: 0 iguais, 2 nada em comum), e `scripts/paired-rates.py` compara dois relatórios da mesma semente.

## O que falta para fechar a #185
- Par da mesma semente nos dois extremos de cada faixa (20 sementes × 15 anos), com o efeito registrado.
- O experimento de arredondamento, com IC90.
- Se a direção de um efeito contrariar uma fonte, o número muda, com decisão registrada.
