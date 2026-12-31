# Números do cérebro (#185)

> Como o cérebro usa cada um: [brain.md](brain.md). Todos são dado do cenário, no bloco `Rules.Brain`
> ([scenario-rules.md](scenario-rules.md)); sem o bloco, vale o padrão da tabela e o mundo é o de sempre.

**Nenhum destes números tem fonte de comportamento humano.** Foram escolhidos por engenharia (AD-160 e AD-160b) e estão
aqui como **escolha de modelo**. A faixa testada também é escolha. **A varredura rodou em 29/12/2026** e nenhum valor mudou: só dois
dos nove números têm efeito que se separa do acaso.

| Número | Padrão | O que é | Origem | Faixa testada | Efeito medido | Confiança |
|---|---|---|---|---|---|---|
| `CriticalNeed` | 30 | fome ou sede (0–100) em que o corpo decide sozinho | escolha | 20–40 | nada além do acaso | baixa |
| `LeisureNeedFloor` | 50 | fome e sede mínimas para o tempo livre sair da rotina | escolha | 40–70 | com 70: trabalho −5,6%, sede crítica −8,4%; com 40: +1,5% e +5,9% | média: repetido em outras 20 sementes |
| `PantryDayValue` | 20 | pontos por dia de comida e água na despensa | escolha: a despensa vale mais que a moeda | 10–40 | nada além do acaso | baixa |
| `MoneyDayValue` | 10 | pontos por dia de comida que a moeda compra | escolha: idem | 5–20 | nada além do acaso | baixa |
| `ValueHorizonDays` | 4 | dias de reserva que ainda contam | escolha | 2–10 | nada além do acaso | baixa |
| `WageHoursPerMonth` | 270 | horas por que se divide o salário do mês | escolha: 9 h em 30 dias | 170–300 | nada além do acaso | baixa |
| `GainStep` | 20 | degrau do ganho, em milésimos | escolha: bytes do mundo salvo | 1–50 | nada além do acaso | baixa |
| `MeanStep` | 16 | degrau da expectativa, em pontos | escolha: bytes do mundo salvo | 1–32 | com 1: sede crítica −20,6%, de 0,63 para 0,50 hora por pessoa ao ano; com 32: nada | média: repetido em outras 20 sementes |
| `LearningPerPoint` | 0,05 | quanto cada ponto de surpresa muda o ganho | escolha: bytes do mundo salvo | 0,02–0,1 | nada além do acaso | baixa |

## Arredondamento da participação
A participação de cada grupo na escolha é guardada em 6 bits (`BrainState.Pending`): resolução de 1/31. `ExactShares` faz
o NPC aprender com os milésimos exatos, só para o experimento: não é campo de cenário nem vai para o mundo salvo.
Medido contra o padrão, em 40 sementes: nada que se separe do acaso. A sede crítica deu +4,4% nas primeiras 20 (de −0,8 a +9,8, IC de
90%) e −0,4% nas outras 20 (de −7,1 a +7,3); as horas de trabalho, 0,0% e −0,1%.

## A varredura
Vila de código, 15 anos, sementes 1 a 20, os dois extremos de cada faixa, cada braço pareado com a média de três corridas do padrão. Os dois
efeitos se repetiram nas sementes 21 a 40.

- **`LeisureNeedFloor`** é o que mais pesa na jornada: no tempo livre a pessoa também pode ficar mais no serviço; com piso maior, ela segue a
  rotina e trabalha menos.
- **`MeanStep`** maior deixa o mundo salvo menor, ao preço de um pouco mais de sede. O tamanho do mundo salvo com degrau 1 não foi medido.
- **Limite:** um efeito menor que uns 10% na fome ou na sede, ou que 2% a 5% na demografia, pode ter passado sem ser visto.
- Nenhuma vila se extinguiu nem teve morte de fome em nenhum braço.
- A tabela inteira, com os intervalos, está na [#185](https://github.com/AlanEdward19/LivingWorld/issues/185).

## Tamanho da rede (#1428)
Vila pequena e cidade média, sementes 1 a 6, 4 anos de aprendizado e 4 semanas medidas hora a hora; diferença pareada contra
os 8 grupos de hoje, média ± erro padrão. "Valor do estado" é o que a rede tenta melhorar; "reconhecida" é a parte das
pessoas cuja semana parece mais com a própria semana anterior do que com a de um colega de ofício.

| Rede | Valor do estado | Reconhecida | Disciplina no trabalho | Ganhos por pessoa | Tempo por decisão |
|---|---|---|---|---|---|
| sem rede | +1,6 ± 0,8 | +0,018 ± 0,017 | −0,149 ± 0,027 | 0 | 307 ns |
| 8 grupos sem aprender | +0,3 ± 1,0 | −0,002 ± 0,009 | −0,010 ± 0,022 | 160 B | igual a 8 |
| 4 grupos | +0,2 ± 0,8 | −0,015 ± 0,017 | −0,016 ± 0,018 | 80 B | 388 ns |
| **8 grupos (hoje)** | 404,8 | 0,379 | 0,145 | 160 B | 359 ns |
| 33 grupos (um por termo) | +0,6 ± 1,0 | +0,022 ± 0,015 | −0,013 ± 0,012 | 660 B | 407 ns |
| 28-16-10 (sem treino) | não medida | não medida | não medida | 1,3 kB | 499 ns |

Nenhum tamanho se distingue do de hoje, então ficam os 8. O que a rede dá é temperamento no tempo livre (disciplina aparece no
trabalho com ela, some sem ela); o que se aprendeu em 4 anos quase não muda a semana. As de 4 e 33 rodaram numa cópia à
parte: 33 não cabe no `Pending` de 64 bits e pediria formato novo de save. Tempo: o menor de 3 rodadas de `BrainDecisionCostHarness`, numa máquina com ruído
(diferenças abaixo de uns 50 ns não contam).

## Como medir
O relatório de demografia aceita um nome de `BrainRules.Variant` ou `Campo=número`, lido pelo mesmo caminho do cenário:

```bash
LW_BRAIN=1 LW_BRAIN_VARIANT="PantryDayValue=40" bash scripts/demography-report.sh
```

Sem `LW_BRAIN=1` a variante é ignorada. `ExactShares=1` liga a participação exata. O relatório traz `variedade` (o quanto
o dia difere entre adultos do mesmo ofício no último mês: 0 iguais, 2 nada em comum), e `scripts/paired-rates.py` compara
dois relatórios da mesma semente.
