# Presença: o que passa de uma pessoa a outra passa em mãos (#68, #202)

Uma coisa só muda de mãos com as duas pessoas no mesmo lugar, no fim de uma ida que gastou tempo. O inventário de quem já
cumpre isso está em [../audits/presence-audit.md](../audits/presence-audit.md). Hoje está pronta a **água entre casas**; as
outras mecânicas entram uma a uma, cada uma com o seu bloco.

## O encontro pendente
Quem precisa ir ao encontro de alguém tem uma ida no livro do mundo (`EncounterLedger`): a quem, o quê, desde quando, até
quando, e se aperta. Ela não é uma ação nova: é uma viagem, e disputa a hora com o resto da vida.

- **A comum** espera o tempo livre; no turno, no sono e na necessidade própria, não sai.
- **A urgente**, e a que já começou, passam à frente do turno e do sono, nunca da própria fome ou sede crítica.
- **O peso vai nas mãos** (`InventionLedger.Carried`): conta na carga e no passo, e desgasta o caminho como qualquer viagem.
- **O encontro** acontece quando os dois estão na mesma célula. Só então a coisa passa, e o evento é gravado.
- **Ninguém em casa**: volta com o que trouxe e tenta de novo 3 horas depois.
- **Morreu no caminho**: a ida acaba, e o que levava fica no chão, como o de qualquer morto.
- **Passou do prazo**: acaba sem efeito. A que ainda não começou vale `ExpireDays` dias; a já começada, o tempo do caminho (no
  mínimo `MaxWalkHours`) mais `UrgentPatienceHours`.
- **Quem levava caiu de cama, ou o jogador o mandou fazer outra coisa**: a ida acaba, a água fica com ele e a casa chama outro.

Enquanto o jogador diz o que a pessoa faz, ela não sai em ida do motor nem recebe uma nova.

## A água entre casas
Com a água do lugar ligada ([city-layout.md](city-layout.md)), cada casa busca a sua. Antes, a casa que não tinha quem fosse
recebia de longe um depósito na despensa. Agora:

1. **Quem pede**: a casa com menos de `AskBelowDays` dias de água e ninguém que possa ir à fonte (só criança pequena, gente de
   cama, ou a mãe de um recém-nascido).
2. **Quem se dispõe**: os parentes e as pessoas de afeto, pela vontade de sempre (altruísmo × proximidade), menor com a
   distância a pé e nula além de `MaxWalkHours` horas.
3. **Quem leva**: a própria pessoa, ou alguém livre da casa dela, de preferência sem emprego.
4. **O que leva**: o que passa de `ReserveDays` dias da própria despensa; sem sobra, enche na fonte e segue de lá. Nunca mais do
   que cabe nas mãos, nem mais do que falta para `ReliefDays` dias.
5. **A entrega**: com alguém da casa para receber. A criança e o doente bebem na hora. Quem recebeu lembra de quem trouxe.

**A sede que aperta** (criança sozinha com a casa seca, doente sem água) chama a casa mais perto que tenha quem venha, primeiro
as que têm sobra. Se em `UrgentPatienceHours` horas a pessoa não saiu, ou saiu e não pode mais chegar, chama a
seguinte, sem repetir quem já não veio.

## Ligar e desligar
Bloco opcional do cenário; ausente, nada exige encontro e o mundo é o de antes, no hash inclusive. Um campo errado ou fora do
intervalo recusa o cenário e diz qual.

```json
{ "Presence": { "Water": { "MaxWalkHours": 2, "ReserveDays": 4 } } }
```

`LW_PRESENCE=on|off` força a escolha nos relatórios (`demography-report` e os do menu de mundos).

## Diagnóstico
- `person-trace` e a sonda de casa mostram as idas pendentes de quem decide (`encontros=[WaterAid#12->household:7 …]`), com o que
  as segura: o prazo e a espera.
- `demography-report`: `agua_socorro` conta as entregas; `dep_casa_sede`, as horas de sede crítica em casa de crianças e velhos.
- Cada entrega é um `AidGiven` (`quem levou|quem recebeu|unidades|water`).

## Ver também
- [household-provisioning.md](household-provisioning.md): como a casa se abastece
- [social-interactions.md](social-interactions.md): o afeto que move a ajuda
