# Doenças do sandbox vividas no corpo (#321, ADR-0060)

> Para humanos. Código: `Illness`, `IllnessLedger`, `IllnessLoader` (Simulation/Objects), `Illness.cs` (Domain/Objects).
> Dado: bloco `Illness` de `scenarios/catalog/home-life.json`. Sem o bloco nada roda (o mundo segue byte a byte).

## Perfis (dado)
| Perfil | Pega de | Incuba | Contagia | Corpo (causa #320) | Imune |
|---|---|---|---|---|---|
| resfriado | ambiente 2,2/ano (1,5 após 60), inverno; contato | 24–72 h | 24 h antes a 96 h depois | dor, fraqueza, febre baixa ~2–5 dias | 30 d |
| gripe | ambiente 0,08/ano, inverno; contato | 24–48 h | 24 h antes a 120 h depois | febre 70: deita e falta | 365 d |
| virose (gastro) | ambiente 0,3/ano; contato | 12–48 h | do sintoma a 72 h | náusea (vômito da #322), dor, febre | 180 d |
| enxaqueca | ambiente 1/ano (16–50) | — | não | dor forte por horas | — |
| crise alérgica | ambiente 0,8/ano, primavera | — | não | leve | — |
| pneumonia | ambiente 0,003/ano (0,012 após 60) | 48–96 h | 48 h | febre alta, procura médico logo | 60 d |
| infecção urinária | só o descuido com a bexiga | 24–72 h | não | dor ~3 dias, febre baixa | — |

A gravidade sorteada (`severity`) escala o pico e a duração do episódio. Média: ~2,2 resfriados por adulto/ano,
~4,4 episódios de qualquer coisa por adulto/ano.

## Descuido (#1150)
`profiles[].neglect {necessidade: casos a mais por ano}`: cada hora com a necessidade abaixo da linha do efeito `sickness`
dela (bexiga 6, higiene 8) corre a fração horária dessa taxa. Uma tarde apertada quase nunca adoece; viver assim, sim.
Substitui a perda de saúde por hora, que deixava gente do sandbox com a saúde no zero em 22% das horas.
- **Higiene** (resfriado 0,6, virose 0,13): lavar as mãos corta 21% das doenças respiratórias (IC 5–34%) e 31% das
  intestinais (19–42%), [Aiello 2008](https://europepmc.org/article/MED/18556606). Sem isso a taxa sobe 1/0,79 e 1/0,69.
- **Bexiga** (urinária 0,8): prender "sempre" tem razão de chances 8,8 (IC 2,4–32), num caso-controle de infecção
  **recorrente** em mulheres após a menopausa ([Zhu 2020](https://europepmc.org/article/PMC/PMC7783248)). É ordem de
  grandeza, sobre uma base suposta de 0,1 caso/ano; o motor não separa por sexo nem dá esse caso a quem se cuida.

**A ida ao vaso no passo de uma hora** (`interrupt.midHour`, `CriticalNeeds.MidHour`): a pessoa faz uma coisa por hora, e 5 minutos de vaso
perdiam a vez para a conversa. Quem está acordado em casa, abaixo de `interrupt.below`, com o vaso funcionando, foi no meio
da hora sem gastar a vez. No passo fino ela anda até lá. Quem dorme e quem desligou o livre-arbítrio ficam como antes.

## Contágio (no evento, nunca por tick)
Chance por contato e via (`contact`): `talk` (a conversa começa), `visit` (a visita entra: visitante × quem está
na casa), `work` (a volta do turno: quem trabalhou no mesmo empregador em horário que se cruza), `shop` (a compra
do remédio com quem atende dentro da loja), `home` (uma vez por hora, só para quem contagia, com cada morador no
mesmo prédio; quem cuida pega pelo `carerFactor`). Sorteio: `OneShot("ill-{via}-{de}-{para}-{ms}")`.
O ambiente: `OneShot("ill-amb-{npc}-{dia}")`, uma chance por dia e perfil (taxa anual × peso do mês ÷ dias do ano).

## Comportamento de quem está doente (NPC; o jogador decide por si)
- **Fica em casa e falta avisando**: é a regra da #320 (`restAbove`, `skipShiftAbove`). O dia do aviso é pago pela
  fração `sickPay` (`withNote` 1,0 com atestado válido; `without` 0 sem). Não conta falta sem aviso.
- **Remédio** (`remedy`): com `fever` ou `pain` ≥ `takeAbove` e a última dose há ≥ `everyH`, toma na pia (uso `medicine`,
  gasta 1 unidade do recurso 60 da casa) e começa o alívio `ill-relief` (picos negativos: alivia, não cura; a gripe
  forte continua acima da linha de faltar). Sem remédio em casa, quem cuida (o cônjuge; não doente) ou o próprio
  (se não precisa de cama) vai à loja aberta mais perto que vende (o Mercado: 40 doses a 2 moedas), compra
  `buyUnits` e volta (fora do mapa, como o turno). Quem tem a hora de sair para o turno antes da volta não vai.
- **Médico** (`doctor`, o posto de saúde, fora do mapa): quem não melhora (`afterH` 48 h ainda ≥ 40), quem desmaiou
  de novo ou quem tem pneumonia vai no horário (07–19, seg–sáb), paga 50 moedas ao caixa da cidade e sai com o
  tratamento (encurta o resto da doença pelo `doctorShorten` do perfil), alívio e atestado de 3 dias.
  Também vai quem alguém da casa (ou a visita) chamou por estar muito mal (`help-called`, #320): a ida é urgente
  (larga o turno). Sem doença no corpo é só a consulta: examina e orienta (aviso `ill-checkup`, texto `checkup`).
  Quem foi examinado segue o tratamento pelos dias do atestado, sem nova ligação, salvo se desmaiar ou cair com outra
  doença depois da consulta, também a do motor ([disease.md](disease.md), #166).
- **Não visita** com a doença em `avoidVisitAbove` (20); quem falou com o doente depois do sintoma não o visita.
- Sarou: imunidade pelo perfil e aviso.

## Para o cliente (contrato, aditivo)
- Avisos no livro da casa (`notices`): `ill-onset`, `ill-recovered`, `ill-bought`, `ill-noMedicine`, `ill-doctor`,
  `ill-noDoctor`, `ill-checkup`; o `sick-call` com atestado tem o texto `sickNote`.
- Quem está na loja ou no médico está fora do mapa (`CareerWork.IsAway`): o corpo não é desenhado, como no turno. #298 (AD-290):
  `career.errand` (`doctor`/`remedy`, a volta) diz ao HUD onde está e quando volta; andar e agir são recusados até lá.
- O uso `medicine` da pia ("Tomar remédio", pose `drink`, recuo `eat`) aparece na oferta de usos como qualquer outro.
- Os sintomas já chegam por `InteriorOccupant.symptoms` (#320). O livro `Illness` vai no snapshot (nulo sem caso).
- A ficha (`NpcInspection`) traz `illness {profile, name, onsetMs, contagious, sawDoctor, sickNoteUntilMs}` do sintoma até a cura
  (incubando não aparece: a pessoa ainda não sabe), `symptoms` e `outfit` — ver [symptoms.md](symptoms.md). O cliente mostra
  ("Doente: gripe · em tratamento · com atestado", "Sente: febre (forte)") e guarda os avisos de saúde no painel O.

## Números (14 dias, sementes 275/11/280, sem doença introduzida)
Casos: 2/1/0 (resfriado + enxaqueca, enxaqueca, nenhum); compras de remédio 1/1/0; faltas 0; demissões 0;
saúde mínima 100; sono 7,98/7,97/8,00 h por pessoa-dia (antes 7,98/7,93/8,00). Semente 280: o mundo segue igual ao de antes.

## Pendências
- Fechadas pela #298 ([groceries](groceries.md)): o fornecedor repõe o remédio da loja (`Shopping.supply`, recurso 60 até 40 a cada 3 dias)
  e o jogador tem a ordem "Ir ao posto de saúde" (`kind: errands`, verbo `doctor`), com as mesmas guardas do NPC.
- Sem letalidade nem complicação (o resfriado não vira pneumonia).
