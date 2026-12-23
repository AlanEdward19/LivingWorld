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

A alocação é medida com `DOTNET_TieredCompilation=0`. Dentro da suíte a fila do JIT nunca esvazia, e o código sem otimizar aloca
no heap o que o otimizado põe na pilha: na CI a `building-occupancy` deu 46 KB por tick, contra 1,8 KB sozinha.

## Por que essas folgas
Em duas baterias de 10 rodadas a 1.000 NPCs, com 300 sorteios de 5 delas em cada:

| O que variou | Medido |
|---|---|
| µs por NPC-tick entre rodadas da mesma bateria (a régua antiga) | 2,07 a 3,35 e 1,94 a 3,89 |
| Total em vezes a referência, entre sorteios da mesma bateria | −8% a +7% |
| Total entre as duas baterias | 16% |
| Excesso de um sistema sobre 1,10 vez a mediana dele | até 0,11% do total |

Os 25% ficam acima dos 16% entre baterias. O 1% do total protege os sistemas de milésimos, em que uma pausa da máquina multiplica
o número. **O que a régua não vê:** piora de tempo menor que 25% num sistema grande. A alocação repete a casa decimal entre
máquinas; os 3% existem para mudança legítima do mundo, que desloca a conta sem ser regressão.

## O teto só desce
- **Melhorou a alocação** além da folga: o gate reprova e pede para apertar, como na catraca de [despertares](wake-cost.md).
  `DOTNET_TieredCompilation=0 LW_RECORD_SYSTEM_COSTS=bytes bash scripts/test.sh --project longrunning --filter Record_system_costs`
  (~10 s, qualquer máquina).
- **Melhorou o tempo**: o teste só avisa, porque é relógio. `LW_RECORD_SYSTEM_COSTS=1`, sem a outra variável e
  com o mesmo filtro, grava o tempo a 1.000 e 5.000 com a máquina parada (~7 min).
- Gravar guarda o **menor** entre o medido e o que já estava. Sistema novo entra com o que mediu; o que saiu do motor sai.
- **Subir um teto** é edição à mão no JSON, com o motivo no PR.

## Quando reprova
`bash scripts/profile.sh` mostra tempo, bytes e chamadas por sistema (< 1 min a 1.000 NPCs). As parcelas fecham com o total, e o
que o relógio gasta sem sistema sai como "fora dos sistemas". Para comparar duas árvores: `scripts/compare-simulation-cost.sh`.
Os dois medem com `DOTNET_TC_CallCountingDelayMs=0` e gravam o modo do JIT junto do número: com o atraso padrão, a primeira
chamada tardia de um caminho novo aparecia como +3% a +5% de CPU sem custo de verdade (AD-186).

## Medição de referência
2026-12-23, `main` em 73da0294: contêiner de 4 núcleos (Intel Xeon 2,3 GHz) sem outra carga, e runner da CI (AMD EPYC 9V74):

| | 1.000 NPCs | 5.000 NPCs |
|---|---|---|
| Total em vezes a referência: contêiner / CI | 7,61 / 7,74 | 55,9 / 52,3 |
| µs por NPC-tick no contêiner, 4 medidas | 1,99 a 2,62 | 2,75 a 3,84 |
| Alocação por tick (sem camadas / em camadas) | 41,3 KB / 41,0 KB | não medida / 199 KB |
| `behavior-decision` | 80% | 82% |
| `building-occupancy` | 5% | 5% |
| `population-relationship` | 5% | 4% |

O teto gravado é o menor das duas máquinas. A exceção é `population-mutual-aid` a 5.000, que ficou com o maior (0,54): variou de
0,06 a 0,79 entre medidas, e a causa não foi medida.
