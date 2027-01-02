# ADR-0089: O mundo só desacelera para quem corre quando ele joga sozinho

- **Status**: aceito
- **Data**: 2026-12-25
- **Decisores**: agente da #1163, por delegação da sessão de orquestração (decisão pedida como a mais simples e reversível)

## Contexto
Quem corre a dezenas de metros por segundo não consegue dirigir o corpo no tempo de todos. O poder pede então que o mundo ande devagar para ele
(`time.scale`). O relógio do mundo é um só (ADR-0050): com outros jogadores na mesma vila (#511), desacelerar para um é desacelerar para todos.

## Decisão
- **A escala é ritmo do hospedeiro, não estado do mundo.** `HighSpeed.ScalePercent` só lê; `SimulationHost.Plan` dá um tick com menos mundo, à mesma
  cadência real. O Δ fica no registro do jogador, como em qualquer troca de velocidade: os mesmos atos com os mesmos Δ dão o mesmo mundo.
- **O pedido é dado do poder**: um token `time.scale:<m/s>:<% do mundo>` por degrau. Desde a #1361 a escala passa de um degrau a outro
  aos poucos, e o degrau que faria quem corre se ver mais devagar ao acelerar vale só até onde a velocidade na tela ainda sobe.
- **Só com um jogador no mundo, e na velocidade 1×.** Quem escolheu 3× ou o pulo manda no relógio. Entrou outro jogador, o mundo volta a 1× na hora.
- **Com mais de um jogador não há desaceleração.** Quem corre fica com o que já é do corpo dele e não do relógio: a reação (`attribute.reaction-speed`) freia
  antes do choque e enxerga outro corredor; e o cliente ajuda a mira, puxando o alvo para a pessoa mais perto dela.
- **O NPC corredor nunca muda o relógio**: chega no tempo certo e quem está na rua vê o rastro.

## Alternativas consideradas
- Escala local (o corredor no tempo dele, o resto no de todos): dois relógios no mesmo mundo; cada encontro teria de dizer em qual deles acontece.
- Voto ou turno entre os jogadores: uma regra social para um caso que ainda não tem quem jogue.
- Desacelerar para todos quando alguém corre: um jogador pararia a partida dos outros à vontade.
- Manter o Δ e dar menos ticks por segundo: o corpo só obedeceria duas vezes por segundo a 10% do tempo, e as curvas ficariam impossíveis.

## Consequências
- Sem o token, nada muda: nem o plano do relógio, nem o mundo.
- Voltar atrás é apagar uma linha em `SimulationHost.Plan`; o mundo salvo não guarda a escala.
- Se o multijogador (#511) quiser tempo por pessoa, este ADR é substituído, e o token continua a valer como o pedido do poder.
- Adendo (2027-01-02, #1361): com a supervelocidade de quem joga acesa, a escala é fixa no mais devagar que a velocidade máxima deste corpo permite, correndo, parado, pulando ou voando; o esforço muda só a velocidade dele.
