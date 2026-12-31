# Dias, meses e anos por segundo (#1466)

Os ritmos longos são degraus da régua do tempo depois do pulo. **O mundo é o mesmo do pulo**: os mesmos ticks de uma hora, na mesma
ordem; muda só quantos cabem num segundo real, quantas vezes se mostra e quantas se grava. Base: [real-time-rhythm](real-time-rhythm.md).

## Quais (`LongPace`, dado do mundo)
`{"Players": {"Time": {"LongPaces": ["day", "week", "month", "year", "max"]}}}` é o padrão de quem não declara; aceita um número antes
(`"3 month"`) e a lista vazia tira todos. Valor que não se lê é recusado com o nome do campo. O degrau é a posição: −2, −3, … (−1 é o pulo).

`GET /simulation/status` traz `longPaces` (`rung`, `label`, `hoursPerSecond`; nulo no «Máximo») e `achievedHoursPerSecond`, o que o laço
está conseguindo nos últimos 2 s. A régua do cliente monta os degraus dessa lista e mostra o conseguido ao lado.

## Quem pode
- Sem jogador: quem olha, por `POST /simulation/observer-speed` com o degrau.
- Com jogadores: só o admin, por `POST /simulation/accelerate` com `{"on": true, "rung": -5}`.
- Quem joga continua com o pulo dele. O corpo parado sem ordem passaria fome, e o pulo para por isso.

## Como o laço corre (`TickLoopService.RunLongSlice`)
Seção `LongRun` da configuração do servidor:

| Campo | Padrão | Papel |
|---|---|---|
| `SliceMs` | 40 | quanto o laço segura o mundo de uma vez; quem pede algo espera no máximo isto e o tick em curso |
| `BreathMs` | 1 | folga entre duas fatias, em que os pedidos entram |
| `UpdatesPerSecond` | 4 | envios por segundo real a quem olha, com os últimos acontecimentos (`EventsPerUpdate`, 40), sem os de ruído |
| `SaveEverySeconds` | 10 | gravação, sempre numa virada de dia |

- **Sem atraso acumulado**: o que não coube é esquecido (a dívida vai até duas fatias). A máquina lenta anda mais devagar.
- **Pausar ou trocar de ritmo** mostra e grava o que faltava. Uma queda no meio perde no máximo o que se correu em `SaveEverySeconds`.
- **Multiverso**: grava em toda virada de mês (os instantes a que se volta) e todo dia se há outro universo no registro, que aprende na
  gravação (`SavedWorldLibrary.SavesEachDay`).
- As consultas que percorriam o mundo sem trava (`/npcs`, comércio, tesouro, tecnologias, cérebro) agora esperam a fatia
  (`WithStillWorld`): no meio de um tick a lista mudava sob a leitura.

## Medida (`scripts/long-span.sh`; seed 7, 4 núcleos, contêiner na nuvem)
Com a API no ar e o disco (`--api`). «Antes» é o laço antigo sem o teto de 8 horas por segundo; na tela, o pulo dava 0,3 dia/s.

| Mundo | Quem olha | Antes, dias/s | «Máximo», dias/s | «Máximo», ano/s | Envios/s |
|---|---|---|---|---|---|
| Vila (40 vivos) | ninguém | 45 | 236 | 0,65 | 0 |
| | mundo e cidade | 24 | 337 | 0,94 | 1.162 → 9 |
| Cidade média (148) | ninguém | 31 | 108 | 0,30 | 0 |
| | mundo e cidade | 16 | 111 | 0,31 | 767 → 9 |
| Metrópole (385) | ninguém | 14 | 32 | 0,09 | 0 |
| | mundo e cidade | 7 | 30 | 0,08 | 328 → 8 |

Só 4 s por caso, dez dias depois do começo: vale a ordem de grandeza, não o último dígito (a vila «com» passou a «sem»). Quem pede
`/npcs` espera ~32 ms na mediana.

Onde ia o tempo, por dia de mundo (180 dias depois de 60; motor / projeção de 24 horas / gravação, em ms): vila 6,5 / 20 / 17;
cidade média 14 / 28 / 31; metrópole 39 / 81 / 85. Eram a projeção e a gravação; agora é o motor.

## O limite real
**Nenhum desses mundos chega a 1 ano/s nesta máquina.** O motor sozinho, em 180 dias, faz 0,43 ano/s na vila, 0,20 na cidade média e
0,07 na metrópole (~26 dias/s): um século da metrópole leva ~23 minutos. «1 ano/s» é o pedido; a régua mostra o conseguido.
