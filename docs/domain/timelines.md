# Linhas temporais — ramificação

Viagem no tempo neste mundo **não altera o passado**. Ela cria uma linha nova a partir
dele. Nada é apagado, nada é reescrito, nenhum paradoxo é possível — e o preço é que você
não volta para casa.

## Por que ramificação, e não reescrita

O motor é determinístico, o log é append-only e o hash é o gate de tudo. Reescrever o
passado atacaria os três. Ramificar não ataca nenhum: **o salto é ele próprio um evento
anexado**, e a linha nova é uma reidratação do snapshot de T com esse evento inserido.

Isso já existe. Snapshot + replay determinístico é a Fase 1; reaplicar o log a partir de um
ponto intermediário é critério da Fase 3. Ramificar é usar o que o motor já sabe fazer.

## Anatomia de um branch

```
linha A  ──●───────●───────●───────●──▶   segue existindo, intocada
           │ T=ano 54
           └──────────●───────●──▶ linha B (viajante chega aqui)
```

| Propriedade | Como funciona |
|---|---|
| Origem | snapshot da linha-mãe no tick de divergência |
| Armazenamento | copy-on-write: o branch custa só a divergência, não o mundo inteiro |
| Seed | `seed_B = H(seed_A, tick_divergência, id_intervenção)` — determinismo preservado |
| Identidade | toda entidade e toda linha de log carregam `BranchId` desde a Fase 3 |
| Mãe | imutável e indiferente. O que você faz em B nunca toca A |

## Nada garantido

O salto não é um botão. É uma rolagem, e a **inércia histórica** do destino é a
dificuldade (`Multiverse.Travel`, #1070; o grau causal ainda não entra, porque o fato não guarda a causa):

```
dificuldade = BaseDifficulty + PerDecade × décadas + FactWeight × √( Σ significância × (1 + escrito + viu) )
escrito = WrittenBonus se há livro; viu = WitnessBonus × √(testemunhas vivas que não são do próprio fato)
```

Matar um camponês anônimo do ano 12 é barato. Impedir a fundação de Valen — 400 anos de
livros, canções e uma dinastia pendurada nela — é quase impossível.

Modos de falha, todos com consequência real: chegada no tick errado, chegada em pedaços,
máquina consumida no processo, branch natimorto, viajante preso sem retorno, e a pior —
o salto funciona e ninguém do outro lado acredita em quem você diz que é.

## No motor (#690, ADR-0068)

O bloco `Multiverse` do cenário liga tudo; sem ele, o mundo é o de antes. Só um universo roda por vez: os outros
esperam em disco e vivem o que faltou quando alguém os visita. O passado gravado rareia com a idade (dia, mês, ano).

| Rota `/multiverse/` | O que faz |
|---|---|
| `universes` | os universos, a data de cada um e até onde a história já foi vivida |
| `timeline` | instantes a que dá para voltar, ramos, fatos notáveis e o que atravessou |
| `jump` | volta a um instante gravado e abre a linha; para a frente, vive o tempo que falta |
| `enter` | vai a outro universo, simulando antes o que ele deve (andamento em `jobs/{id}` ou `jobs/current`; `DELETE` cancela) |
| `DELETE universes/{id}`, `collect` | apaga uma linha (`?pinned=true`: mesmo fixada), ou todas as que nada segura (admin) |
| `/admin/events/{id}/rewrite` | reescreve um fato (#62): linha nova antes dele, com quem mandou, quando e qual fato; nasce fixada; `/admin/rewrites` lista |
| `diff`, `preview` | duas linhas no mesmo instante: números, primeiro fato diferente e quem vive só de um lado (`playerId`: marca os conhecidos dele); `/admin/diff` traz também os fatos mais marcantes que só um lado viveu; o que se acha num instante, o custo e o risco de ir |

O viajante chega como um corpo novo, com vínculo para quem ele é lá; em casa consta como sumido e, na volta, retoma
o próprio corpo. Quem conduz um personagem precisa de um poder ou de um artefato (o que só volta no tempo também leva para casa); o admin manda sem rolar. Ramificar uma
linha com um visitante dentro faz dele dois, com a mesma casa: o corpo de lá espera o original, e a cópia chega como outro eu.
O poder vai no ponto em que estava (recarga, energia, forma), e o objeto que o dá vai no corpo; o que as leis de lá não conhecem
espera em casa. Quem morre longe não volta: o jogador dele fica sabendo, e em casa ele segue sumido; numa linha aberta antes dessa morte ele está vivo, e esse pode voltar. As lembranças e
crenças vão com ele, mas o lugar ou a pessoa que não existe lá não pesa no que ele decide; em casa volta a pesar.

## Colapso de branch

Branch é barato, mas não é grátis, e nada impede mil deles. A viabilidade resolve isso
dentro da ficção: um branch precisa de **âncora** — um habitante, um viajante, um artefato,
uma consequência pendente. Sem âncora, a estabilidade dele cai a zero e ele pode ser coletado.

A coleta é sempre uma ordem: nada some sozinho. O que limita o custo é o teto, de universos e de disco: cheio, a linha
nova é recusada, e a passagem que alguém abriu dentro do mundo falha em quem a abriu.
Quem pagou a travessia e não pôde ir (a linha não abriu, outro jogador entrou) recebe de volta o custo; cancelar não devolve.
Enquanto a pessoa está fora, o corpo dela em casa não pode ser assumido, e nenhum universo de que a volta dela dependa se apaga.

## O que isso desbloqueia

O viajante carrega conhecimento e objetos entre linhas, e é a única testemunha de um mundo
que ninguém mais viveu. Dá para **visitar** a linha que se abandonou e ver no que deu. A
perda é permanente: sem fusão de branches, o que ficou para trás ficou. E o passado continua não sendo confiável — dentro de cada linha, a história segue se
degradando em relato. Um viajante que volta a uma linha 50 anos depois encontra livros que
contradizem a própria memória, e não tem como provar nada.

Conquistadores entre linhas, artefatos que ramificam ao serem usados e cultos de uma linha perdida saem do mesmo mecanismo.

## Ver também
- [timelines-words.md](timelines-words.md) — quem vem de outro período · [timelines-passages.md](timelines-passages.md) — a travessia que leva tempo · [timelines-signature.md](timelines-signature.md) — o preço de ficar longe de casa · [timelines-alteration.md](timelines-alteration.md) — o rastro de quem muda a história · [timelines-guardian.md](timelines-guardian.md) — quem zela por ela
- [historical-memory.md](historical-memory.md) — inércia histórica e degradação do passado
- [powers.md](powers.md) — custo, rolagem e falha valem para qualquer potência
- [time-and-ticks.md](time-and-ticks.md) — relógio, snapshot e agendamento
- [cosmos.md](cosmos.md) — raças e artefatos capazes de manipular tempo
- [simulation-lod.md](simulation-lod.md) — branch inativo cai para resolução agregada
