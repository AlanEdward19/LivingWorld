# A dose que adoece (`Exposures[].Sickness`)

O que emana de um lugar, de um animal ou de um objeto pesa em quem está perto. Só com `HealthPerDose`, a saúde para em 1 e a pessoa fica
ali por semanas, sem piorar nem reagir (#1323). Com `Sickness`, ela adoece, desconfia, se afasta, procura quem trate ou morre.

## Dado
`Origins.Exposures[].Sickness`, por tipo do que emana. Ausente: o mundo é idêntico ao de antes.

| Campo | O que diz | Sem ele |
|---|---|---|
| `From` | dose a partir da qual adoece | obrigatório |
| `HealthPerDay` | saúde que perde por dia enquanto a dose passa de `From` | obrigatório |
| `NoticePercent` | chance por dia de o doente desconfiar; cada adulto da casa tem a metade | 25 |
| `MistakePercent` | chance de culpar a coisa errada; no dia seguinte pensa de novo | 30 |
| `AvoidDays` | por quanto tempo evita o que lhe fez mal | 365 |
| `Care` | `Skill`, `Level` (10), `Fee` (0), `CutsPercent` (50): quem trata tira parte da dose | ninguém trata |

## O que acontece (`PowerSickness`)
- De hora em hora, só quem está no livro de doses é lido. Doente, perde saúde até morrer, com a causa `exposição`.
- Às 9 h, o doente e os adultos da casa pensam no que mudou. Quem acerta aponta a fonte que o alcançou; quem erra perde dias. Alcançado por outra, muda de ideia.
- Sabendo, e se é um objeto na casa, levam-no para o chão mais perto de onde ele não alcança casa nenhuma. Quem recebe poder do objeto só o
  larga se é o doente ou se importa com os outros.
- Sabendo, e se é um lugar, passa o tempo livre longe dele. A dose cai `DecayPerDay` por dia.
- Quem sabe tratar e está na cidade tira parte da dose, pela paga; dentro de casa, de graça. Tratar é praticar.
- Quem um jogador conduz adoece igual, mas não gasta moeda, não larga o objeto nem se afasta sem a ordem dele. O corpo avisa (`danger` com
  id `sick`: enjoo e fraqueza, sem a causa), o tempo acelerado para quando ele piora, e em «Sua vida» ele pede a quem saiba tratar, pela paga,
  uma vez por dia.

Limite: a família não se muda quando a própria casa está ao alcance de um lugar que emana. Ela conta com o cuidado.

## Registro
`ExtraordinaryEffectApplied` com `pessoa|dose.sickness|tipo|adoeceu, melhorou, culpou outra coisa, desconfiou, levou para longe ou tratou|quem`.

## Fontes
Os números são de jogo e precisam de conferência.

- [powers-realtime.md](powers-realtime.md) · [power-arrivals.md](power-arrivals.md)
