# Custo por sistema com catraca (#158)

> O sensor de escala diz que o tick ficou mais caro; esta catraca diz **quem** ficou. Cada sistema tem um teto de tempo e
> um de alocação em `tests/baselines/system-costs.json`, medidos no segundo mês do fixture de escala (seed 42, 720 ticks).
> O primeiro mês aquece o JIT e os caches do mundo e não conta.

## As duas réguas
| Régua | Onde roda | Unidade | Folga |
|---|---|---|---|
| Alocação por sistema, 1.000 NPCs | todo PR (`SystemCostRatchetTests`, Unit) | bytes por tick | 3% + 1,5% do total (o total: 3%) |
| Tempo por sistema e total, 1.000 NPCs | fase quieta (`SystemCostTests`, `Category=Timing`) | vezes a referência | 25% + 1% do total (o total: 25%) |
| Tempo por sistema e total, 5.000 NPCs | fase quieta da noite (`Category=Heavy`) | vezes a referência | 25% + 1% do total (o total: 25%) |

O teste reprova com o nome do sistema, o medido, o gravado e o teto. O par de mutação está no mesmo arquivo: 0,15 ms de espera
por hora na `economy-production` (0,4% do tick) reprova e só ela é nomeada.

## A unidade: a referência da máquina
`ReferenceWork` é um trabalho fixo, sem código do motor e sem alocar, que corre entre os ticks (uma fatia a cada 6). O custo
de um sistema é o tempo dele dividido pelo dela na mesma rodada: máquina mais lenta, ou dividida, atrasa as duas. Mudar esse
arquivo muda a unidade, e o baseline inteiro precisa ser regravado.

@@VARIANCIA@@

## Por que essas folgas
@@FOLGA@@

## O teto só desce
- **Melhorou a alocação** além da folga: o gate reprova e pede para apertar, como na catraca de [despertares](wake-cost.md).
  `LW_RECORD_SYSTEM_COSTS=bytes bash scripts/test.sh --project longrunning --filter Record_system_costs` (~10 s, qualquer máquina).
- **Melhorou o tempo**: o teste só avisa, porque é relógio. `LW_RECORD_SYSTEM_COSTS=1` com o mesmo filtro grava tempo e
  alocação a 1.000 e 5.000 com a máquina parada (~5 min).
- Gravar guarda o **menor** entre o medido e o que já estava. Sistema novo entra com o que mediu; o que saiu do motor sai.
- **Subir um teto** é edição à mão no JSON, com o motivo no PR.

## Quando reprova
`bash scripts/profile.sh` mostra tempo, bytes e chamadas por sistema (< 1 min a 1.000 NPCs). As parcelas fecham com o total, e o
que o relógio gasta sem sistema sai como "fora dos sistemas". Para comparar duas árvores: `scripts/compare-simulation-cost.sh`.
Os dois medem com `DOTNET_TC_CallCountingDelayMs=0` e gravam o modo do JIT junto do número: com o atraso padrão, a primeira
chamada tardia de um caminho novo aparecia como +3% a +5% de CPU sem custo de verdade (AD-186).

## Medição de referência
@@REF@@
