# Custo dos despertares de NPC (#152)

> A decisão é a maior parte do tick, e o custo dela é proporcional ao número de despertares. Esta página guarda a régua
> (fração sem efeito), a tabela "ação antes → depois" na árvore atual e o que os dados decidiram. Histórico: AD-126,
> AD-129 (despertar por evento, fila própria), AD-287 (régua e catraca), AD-300 (o ócio de 2 h fica).

## Régua: fração sem efeito com catraca

- **Sem efeito** = a ação em curso continuou a mesma, sem ser concluída nem reiniciada (`NpcWakeCounters`, volátil,
  fora do hash). Despertar que conclui a ação e a reescolhe (o ócio de 2 h, abaixo) conta como **com** efeito.
- Medida no mundo do sensor de escala (seed 42, 1 mês-sim, contadores zerados depois de criar o mundo) e gravada em
  `tests/baselines/scale-sensor.json` (`WakesWithoutEffectFraction`): **3,80%** a 1.000 NPCs, **3,56%** a 5.000 (era 19,97% e
  22,66% quando a régua nasceu, 41,7% e 44,9% antes dela).
- `WakeEffectRatchetTests` (Unit, no gate) prende os 1.000; `WakeEffectRatchetLargeTests` (Heavy, nightly) os 5.000.
  Folga de 0,5 ponto: subir além dela reprova; descer além dela também reprova, pedindo para regravar de propósito
  (`LW_RECORD_WAKE_FRACTION=1 bash scripts/test.sh --project longrunning --filter Record_wake_fraction`). É determinística:
  não é `Category=Timing` e dá o mesmo número em qualquer processo.

## Tabela "antes → depois" (2026-12-23; % de todos os despertares, 1.000 | 5.000)

Sai de `bash scripts/profile.sh [--pop 5000 --ticks 240]` (as maiores linhas; `LW_PROFILE_TRANSITIONS=N` mostra mais): os contadores
guardam causa, ação antes, ação depois e efeito só com o perfil ligado. Despertares por tick: 372 (1.000) e 1.847 (5.000). Por
causa, a 1.000: fim de ação 52,5%, fronteira de rotina 19,0%, chegada na mesma hora 15,0%, necessidade cruzando o limiar 10,8%,
necessidade já urgente 2,0%, atenção 0,4%, chegada marcada 0,2%.

| Sem efeito (causa: antes → depois) | 1.000 | 5.000 |
|---|---|---|
| necessidade já urgente: trabalhando → trabalhando | 0,85% | 0,73% |
| necessidade cruzando: comendo → comendo | 0,56% | 0,60% |
| fronteira de rotina: dormindo → dormindo | 0,34% | 0,23% |
| fronteira de rotina: comendo → comendo | 0,33% | 0,27% |
| fronteira de rotina: trabalhando → trabalhando | 0,29% | 0,23% |
| necessidade cruzando: ócio → ócio | 0,27% | 0,32% |

| Com efeito, os maiores | 1.000 | 5.000 |
|---|---|---|
| fim de ação: ócio → ócio (2 h, reescolhido) | 17,5% | 19,5% |
| necessidade cruzando: comendo → dormindo | 8,0% | 8,1% |
| chegada na mesma hora: viagem → trabalho | 6,6% | 5,9% |
| fronteira de rotina: ócio → viagem | 6,4% | 5,8% |
| fim de ação: conversa → conversa | 5,8% | 5,9% |
| fim de ação: trabalho → viagem (o turno acabou) | 5,7% | 5,6% |

Contra a tabela de novembro: o turno e o sono deixaram de acordar à toa (AD-346) e a ida de segundos chega na mesma hora (#353), em
vez de marcar um despertar. Nenhuma linha sem efeito passa de 0,9%: não sobra corte grande aqui, só custo por decisão (#153).

## Item 1b: solidão no turno ou no sono, e a virada para o que já se faz (#469, AD-346)

No passo de hora em hora, a solidão não marca despertar de quem trabalha ou dorme (nem a crítica, de 3 em 3 h) e a virada da
rotina para a ação que a pessoa já faz não acorda: 9 em cada 10 desses não mudavam nada, e o fim da ação em curso acorda e decide.
A 1.000: despertares 277 222 → 270 695, sem efeito 20 186 → 13 566; a catraca fica em 4,81% (1.000) e 4,54% (5.000).

## Item 2: necessidade urgente que a ação em curso não atende (fica como está)

Na árvore de hoje são 2,0% dos despertares (eram 9,5%), e **em viagem são 0,00%**: quem viaja com fome não reavalia mais de hora em
hora (AD-187) e quase toda ida chega na mesma hora (#353). O caso que abriu o item acabou sem mudar regra nenhuma. O que sobra é o
trabalhador com fome no turno (1,1% dos despertares) e quem está à toa (0,6%); 20% deles trocam de ação. Em novembro, com 9,5%, 46–48%
trocavam: cortar atrasaria escolhas reais (largar o turno para comer) para ganhar no máximo 1,2% dos despertares.

## Item 3: ócio curto reescolhido (#343, AD-300: fica como está)

O ócio dura 2 h e, no fim, é reescolhido em 76–78% dos casos hoje (88–89% em novembro): 17,5% (1.000) e 19,5% (5.000) de todos os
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
