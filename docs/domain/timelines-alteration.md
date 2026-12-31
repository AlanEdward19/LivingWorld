# O rastro de quem muda a história (#1173)

Quem é de fora e entra num acontecimento daqui altera a história deste universo, e isso deixa **sinal**. A regra é do cenário
(`Multiverse.Alteration`, `AlterationRules`); mundo novo com o bloco `Multiverse` a tem, `"Alteration": { "Enabled": false }` desliga, e mundo
salvo antes dela continua sem ela.

## O que soma

A conta é por acontecimento, quando ele se registra. O mundo nunca é varrido, e onde ninguém de fora chegou não há conta.

| O que houve | Peso |
|---|---|
| Uma vida tirada, ou salva (criança perdida achada, órfão acolhido, desaparecido encontrado) | `Life` (1) |
| Um filho de quem é de fora | `Birth` (0,5) |
| Outro fato em que ele entrou, a partir da significância `DeedFrom` | `Deed` (0,3) × significância |
| A chegada por uma passagem | `Crossing` (0,15) |
| Um objeto de poder que trouxe e deixou ao partir | `LeftObject` (0,4) |
| Cada dia vivendo aqui ([assinatura](timelines-signature.md)) | `Presence` (0,001) × o quanto difere e não está escondido |

O ato pesa mais se foi com alguém marcante (`1 + Notable × √fatos` que a história guarda dele) e se foi visto
(`Unseen + Witness × √testemunhas` acordadas e com a vista livre). O sinal se apaga `FadePerDay` por dia.

A morte por doença ou acidente não conta: não foi ele. O tratamento médico ainda não registra um fato, e por isso curar alguém não soma.

## Passar despercebido

- Agir sem ninguém olhando, e com quem a história não guarda.
- Não deixar para trás o que trouxe.
- Esconder a assinatura.
- Fazer por outra pessoa: sem ninguém de fora no acontecimento, não há rastro.

## Quem percebe

Quando o sinal cresce `Threshold` desde a última vez, em `DelayDays` ele pode ser sentido: só o ano, a cidade e o tamanho. Em mais
`PreciseDays`, o lugar e a pessoa do rastro mais forte. O que já se notou se perde quando o sinal cai à metade do limiar.

Sente quem tem um poder de `Perceivers`, conforme a força (`Strength`) e a distância (`RangeM`, zero = de qualquer lugar). A pessoa guarda a
lembrança, e é dela que fala numa conversa. Os outros não reparam em nada. O pacote *Fio das Horas* dá isso a quem tem o fio.

## Para a tela

`GET /multiverse/crossing?playerId=` traz `altered` só para quem sente: `year`, `city`, `size` (1 a 3) e, mais tarde, `x`, `y` e `who`.

## Ver também
- [timelines.md](timelines.md) — inércia da história · [timelines-signature.md](timelines-signature.md) — quem não é daqui
