# Custo por sistema com catraca (#158)

> O sensor de escala diz que o tick ficou mais caro; esta catraca diz **quem** ficou. Cada sistema tem um teto de tempo e
> um de alocação em `tests/baselines/system-costs.json`, medidos no segundo mês do fixture de escala (seed 42, 720 ticks).
> O primeiro mês aquece o JIT e os caches do mundo e não conta.

## As duas réguas
| Régua | Onde roda | Unidade | Folga |
|---|---|---|---|
| Alocação por sistema, 1.000 NPCs | todo PR (`SystemCostRatchetTests`, Unit, em processo próprio) | bytes por tick | 3% + 1,5% do total (o total: 3%) |
| Tempo por sistema e total, 1.000 NPCs | fase quieta (`SystemCostTests`, `Category=Timing`) | vezes a referência | 25% + 1% do total (o total: 25%) |
| Tempo por sistema e total, 5.000 NPCs | fase quieta da noite (`Category=Heavy`) | vezes a referência | 25% + 1% do total (o total: 25%) |

O teste reprova com o nome do sistema, o medido, o gravado e o teto. O par de mutação está no mesmo arquivo: 0,15 ms de espera
por hora no `resource-process` (0,1% do tick) reprova e só ele é nomeado. Quem reprova no tempo é medido de novo, e o veredito
sai de todas as rodadas: regressão fica, máquina ruim por um minuto não.

## A unidade: a referência da máquina
`ReferenceWork` é um trabalho fixo, sem código do motor e sem alocar, que corre entre os ticks (uma fatia a cada 6). O custo
de um sistema é o tempo dele dividido pelo dela na mesma rodada: máquina mais lenta, ou dividida, atrasa as duas. Mudar esse
arquivo muda a unidade, e o baseline inteiro precisa ser regravado.

O mundo é determinístico, então a hora N faz o mesmo trabalho em toda rodada. O custo é a mediana das rodadas **hora a hora**,
somada no mês: uma pausa da máquina estraga uma hora de uma rodada, e a mediana a descarta.

**A coleta de lixo tem linha própria.** A alocação é determinística, então a pausa (37 a 45 ms) cai no mesmo tick em toda rodada e
virava custo de quem estava rodando: um sistema mensal de 1 ms saiu com 40. Ela é descontada dos sistemas, continua no total e
não tem teto próprio, porque a 1.000 NPCs é zero ou uma pausa conforme a máquina. Quem a segura é o teto de alocação.

A alocação é medida com `DOTNET_TieredCompilation=0`. Dentro da suíte a fila do JIT nunca esvazia, e o código sem otimizar aloca
no heap o que o otimizado põe na pilha: na CI a `building-occupancy` deu 46 KB por tick, contra 1,8 KB sozinha.

## Por que essas folgas
Cinco gravações de 9 rodadas (1.000 NPCs) e 5 rodadas (5.000), em quatro máquinas:

| Máquina | Total a 1.000 | Total a 5.000 |
|---|---|---|
| Contêiner, Intel Xeon 2,3 GHz, duas vezes | 7,61 e 8,35 | 55,9 e 55,7 |
| CI, AMD EPYC 9V74 | 7,74 | 52,3 |
| CI, Intel Xeon 6975P-C | 8,44 | 47,7 |
| CI, AMD EPYC 9V45 | 6,58 | 53,0 |

Entre modelos de processador o total varia 28% a 1.000 e 17% a 5.000. O teto gravado é a média de duas (contêiner e 9V45), e a pior
fica 13% acima dela: os 25% cobrem isso e a oscilação de até 7% entre sorteios de 5 rodadas. O µs puro oscilou de 1,94 a 3,89 numa só
máquina. O 1% do total protege os sistemas de milésimos. **O que a régua não vê:** piora de tempo menor que 25% num sistema
grande; na máquina mais rápida, até 42%. A alocação deu o mesmo número nas cinco gravações; os 3% existem para mudança legítima do mundo.

## O teto só desce
- **Melhorou a alocação** além da folga: o gate reprova e pede para apertar, como na catraca de [despertares](wake-cost.md).
  `DOTNET_TieredCompilation=0 LW_RECORD_SYSTEM_COSTS=bytes bash scripts/test.sh --project longrunning --filter Record_system_costs`
  (~10 s, qualquer máquina).
- **Melhorou o tempo**: o teste só avisa, porque é relógio. `LW_RECORD_SYSTEM_COSTS=1`, sem a outra variável e
  com o mesmo filtro, grava o tempo a 1.000 e 5.000 com a máquina parada (~7 min).
- Gravar nunca sobe um teto. Os bytes ficam no menor; o tempo só desce quando a queda passa da folga, senão a máquina mais
  rápida apertaria o teto das outras. Sistema novo entra com o que mediu; o que saiu do motor sai.
- **Subir um teto** é edição à mão no JSON, com o motivo no PR.

## Quando reprova
`bash scripts/profile.sh` mostra tempo, bytes e chamadas por sistema (< 1 min a 1.000 NPCs). As parcelas fecham com o total, e o
que o relógio gasta sem sistema sai como "fora dos sistemas". Para comparar duas árvores: `scripts/compare-simulation-cost.sh`.
Os dois medem com `DOTNET_TC_CallCountingDelayMs=0` e gravam o modo do JIT junto do número: com o atraso padrão, a primeira
chamada tardia de um caminho novo aparecia como +3% a +5% de CPU sem custo de verdade (AD-186).

## Medição de referência
2026-12-23, `main` em 345208f3, contêiner de 4 núcleos (Intel Xeon 2,3 GHz) sem outra carga:

| | 1.000 NPCs | 5.000 NPCs |
|---|---|---|
| Teto gravado, em vezes a referência | 7,47 | 54,3 |
| µs por NPC-tick, nas medidas do dia | 1,99 a 2,62 | 2,75 a 3,84 |
| Alocação por tick (o teto a 1.000 é de 2026-12-27; em 23/12 eram 41,3 KB) | 21,7 KB | 199 KB (JIT em camadas, sem teto) |
| `behavior-decision` / `building-occupancy` / `population-relationship` | 79% / 6% / 5% | 82% / 6% / 4% |
