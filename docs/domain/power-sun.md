# Sol como fonte

Quem tira energia do sol (`Energy.Regen: ["sun:<por hora>"]`, [powers-realtime.md](powers-realtime.md)) pode sentir o céu: o bloco opcional `Energy.Sun`
(#1156) diz como. Sem ele, `sun:n` rende `n` por hora ao ar livre das 6h às 18h, como sempre. Vale para jogador e NPC. Campo errado recusa o cenário
citando o campo.

## `Energy.Sun`

| Campo | O que diz | Ausente |
|---|---|---|
| `Stars[]` | o que muda sob cada faixa de cor da estrela (abaixo) | a cor não importa |
| `Height` | quanto o rendimento segue a altura do sol (0 a 100): 100 = o seno da altura; 40 = 60 fixos mais 40 pelo seno | 0: tudo ou nada |
| `Eclipse` | `true`: rende só a parte descoberta do disco; na totalidade, nada | não sente |
| `Weather {Rain, Snow, Storm, Cloud}` | quanto passa com cada tempo (0 a 100); `Cloud` = céu fechado sem chuva (#1250), em proporção no meio do caminho | 100 em cada |
| `PerKm` | quanto a mais (%) por quilômetro acima do mar, no chão ou voando | 0 |
| `Store {Max, Keep, PerHour, Start}` | o sol guardado no corpo (abaixo) | nada |

O que rende agora é o produto de tudo, vezes `Environment.Star` e `body.native`. Com `Height`, inverno, manhã e latitude rendem menos porque o sol
está mais baixo: a altura sai do planeta e da latitude do mundo (`PlanetAstronomy.SunHeightSin`).

## `Stars[] {FromK, ToK, Percent, Power, Effects[], Sickens, Name}`

A cor é a temperatura da superfície, em kelvin: a de `Origins.Environment.StarK`, ou a da estrela de casa do cosmo, ou 5772. A faixa vai de `FromK`
até antes de `ToK`; faixas em ordem, sem se cobrir. Fora de todas, rende 100%.

- `Percent` (−1000 a 1000): o rendimento; negativo tira energia de quem está ao sol.
- `Power` (0 a 100): quanto sobra de cada efeito do poder sob essa estrela.
- `Effects[]`: efeitos passivos que o corpo só tem sob ela.
- `Sickens`: um tipo de `Origins.Weaknesses` ([power-weakness.md](power-weakness.md)); a luz direta vale como contato, na medida em que chega.
- `Name`: como a ficha a chama.

## `Energy.WeakBelow`

Abaixo desta parte da reserva (%), os efeitos do poder caem em décimos com ela, até nada: força, resistência, cura e o resto diminuem, e sem reserva
o poder é recusado. Serve a qualquer fonte, não só ao sol.

## `Store`: quem ficou anos ao sol aguenta mais sem ele

Do que o sol rende, `Keep`% fica também no corpo, até `Max`. Quando o sol dá menos que `PerHour`, o corpo completa até `PerHour` enquanto há
guardado. `Start` (0 a 1) é a parte cheia de quem já viveu ao sol antes de o mundo começar.

## O NPC escolhe quando e onde

No tempo livre, com menos da metade da reserva, vai para fora e fica até quase cheia. Só sai na hora que rende ao menos metade do melhor que ainda
espera do dia e de um céu limpo: aguarda o sol subir, a sombra passar, o tempo abrir. Com menos de um décimo, sai assim que há luz. Vai à rua mais
perto ou, com `PerKm` e relevo, ao ponto mais alto que valha a caminhada. Sob a estrela que lhe tira energia ou o adoece, passa a folga em casa.

## A ficha

`GET /players/{id}/powers` traz `sun {percent, why[], stored?, storedMax?}` só para quem tem o bloco. `why`: `indoors`, `night`, `low`, `eclipse`,
`rain`, `snow`, `storm`, `cloud` ou `star:<Name>`.

## Limites

- O eclipse é o do lugar do mundo (a mesma conta do evento do céu): todos na vila o veem igual, e a fração é a do diâmetro coberto.
- O tempo é o da região no dia. A nuvem sem chuva não se guarda: sai do sorteio do dia e da região e refaz-se igual (`WeatherNow.CloudPm`). O cliente a desenha (`weather.cloudPm`).
- No passo de uma hora a energia usa a média da sombra na hora; no passo fino, o instante de cada contato e degraus de cinco minutos.
