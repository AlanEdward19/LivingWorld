# Custo dos despertares de NPC (#152)

> A decisão é a maior parte do tick, e o custo dela é proporcional ao número de despertares. Esta página guarda a régua
> (fração sem efeito), a tabela "ação antes → depois" na árvore atual e o que os dados decidiram. Histórico: AD-126,
> AD-129 (despertar por evento, fila própria), AD-287 (régua e catraca), AD-300 (o ócio de 2 h fica).

## Régua: fração sem efeito com catraca

- **Sem efeito** = a ação em curso continuou a mesma, sem ser concluída nem reiniciada (`NpcWakeCounters`, volátil,
  fora do hash). Despertar que conclui a ação e a reescolhe (o ócio de 2 h, abaixo) conta como **com** efeito.
- Medida no mundo do sensor de escala (seed 42, 1 mês-sim, contadores zerados depois de criar o mundo) e gravada em
  `tests/baselines/scale-sensor.json` (`WakesWithoutEffectFraction`): **19,97%** a 1.000 NPCs, **22,66%** a 5.000.
- `WakeEffectRatchetTests` (Unit, no gate) prende os 1.000; `WakeEffectRatchetLargeTests` (Heavy, nightly) os 5.000.
  Folga de 0,5 ponto: subir além dela reprova; descer além dela também reprova, pedindo para regravar de propósito
  (`LW_RECORD_WAKE_FRACTION=1 bash scripts/test.sh --project longrunning --filter Record_wake_fraction`). É determinística:
  não é `Category=Timing` e dá o mesmo número em qualquer processo.

## Tabela "antes → depois" (720 ticks; % de todos os despertares, 1.000 | 5.000)

Despertares por tick: 447 (1.000) e 2.335 (5.000). Por causa, a 1.000: fim de ação 33,4%, fronteira de rotina 31,4%,
necessidade cruzando o limiar 14,2%, chegada 11,3%, necessidade já urgente 9,5%.

| Sem efeito (causa: antes → depois) | 1.000 | 5.000 |
|---|---|---|
| fronteira de rotina: dormindo → dormindo | 4,3% | 3,9% |
| necessidade cruzando: trabalhando → trabalhando | 3,4% | 3,9% |
| necessidade já urgente: trabalhando → trabalhando | 3,3% | 3,3% |
| necessidade cruzando: dormindo → dormindo | 1,8% | 2,3% |
| fronteira de rotina: trabalhando → trabalhando | 1,0% | 1,5% |
| fronteira de rotina: passeio → ida a conversar (só o motivo muda) | 0,9% | 1,3% |

| Com efeito, os maiores | 1.000 | 5.000 |
|---|---|---|
| fim de ação: ócio → ócio (2 h, reescolhido) | 14,2% | 16,9% |
| chegada: viagem ao trabalho → trabalho | 4,5% | 3,9% |
| fronteira de rotina: dormindo → viagem ao trabalho | 4,1% | 3,0% |
| fim de ação: trabalho → viagem (o turno acabou) | 4,0% | 3,5% |

## Item 1b: solidão no turno ou no sono, e a virada para o que já se faz (#469, AD-346)

No passo de hora em hora, a solidão não marca despertar de quem trabalha ou dorme (nem a crítica, de 3 em 3 h) e a virada da
rotina para a ação que a pessoa já faz não acorda: 9 em cada 10 desses não mudavam nada, e o fim da ação em curso acorda e decide.
A 1.000: despertares 277 222 → 270 695, sem efeito 20 186 → 13 566; a catraca fica em 4,81% (1.000) e 4,54% (5.000).

## Item 2: necessidade urgente que a ação em curso não atende

9,5% dos despertares; **46–48% mudam a escolha**. Durante a viagem são 1,4% dos despertares e **78–81% mudam a escolha**
(a maioria coincide com a chegada). O que sobra sem efeito na viagem é ~0,3% dos despertares. Decisão com dados: **fica
como está**. Cortar atrasaria escolhas reais (o trabalhador com fome que larga o turno para comer) e mudaria o mundo.

## Item 3: ócio curto reescolhido (#343, AD-300: fica como está)

O ócio dura 2 h e, no fim, é reescolhido em **88–89%** dos casos: 14,2% (1.000) e 16,9% (5.000) de todos os
despertares. O dono liberou mudar o mundo se ficasse mais realista. Medido em pares (mesma seed, um braço por variante;
escala 1.000 × 1 mês e vila padrão seeds 1–4 × 1 ano), contra o ritmo de 2 h:

| Variante | Despertares | Horas com fome urgente | Sede urgente | Saídas a passeio | Refeição na hora, em casa |
|---|---|---|---|---|---|
| só acordar por limiar, fronteira ou evento | −12 a −16% | +10 a +28% | +16 a +29% | −7 a −17% | −13 a −24% |
| + linha da refeição (fome e sede) e bloco do passeio | −8 a −9% | +10 a +18% | 0 a −4% | −1 a −5% | +2 a −17% |
| + horas da janela do passeio (6, 19, 21 h) | −5 a −7% | +10 a +18% | +1 a −4% | −1 a −4% | +1 a −14% |

Por quê: 74% das refeições escolhidas no fim do ócio saem com déficit de fome 40–50, antes da linha da refeição (65).
Vêm da utilidade contínua de comer contra ficar à toa (temperamento, humor, hábito, ganhos do cérebro), que não tem
limiar único para virar despertar. O ritmo de 2 h é a amostragem dessa escolha. Acordar só quando algo muda faz a
pessoa comer mais tarde e passar mais tempo com fome: **menos realista**, então não entra.

## Custo medido (AD-287)

`compare-simulation-cost` (3 rodadas alternadas, medianas), base `feat/gameplay-aaa` → esta branch:

| População | µs/NPC-tick | B alocados/tick |
|---|---|---|
| 1.000 | 1,254 → 1,073 (amostras se sobrepõem: ruído) | 81.575 → 68.460 (−16,1%) |
| 5.000 | 2,030 → 1,975 (−2,7%, ruído) | 389.471 → 307.598 (−21,0%) |

O ganho vem do #245 (alocação das viagens depois do turno); o #152 não mudou código do motor, só a régua. Mundo igual
à base (hashes canônico e volátil, goldens, equivalências).
