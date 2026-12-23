# Interações sociais como dado (#259, S3 do sandbox #246)

Elogiar, abraçar, beijar, discutir, convidar para ver TV: **nada disto está no código**. O motor só conhece mecanismos genéricos (requisito, aceitação por
termos, efeitos, duração, gesto); o que cada interação é vem de `scenarios/catalog/social.json`, estendido pelo período (`CatalogExtends: ["home-life", "social"]`).
Jogador→pessoa e pessoa→pessoa passam pelo mesmo `SocialInteractions.Start`. Decisão: AD-223. Sandbox: [sandbox.md](sandbox.md).

## O bloco `Social`
- `rules`: `adultYears`, `reachM` (alcance para começar), `cooldownMin` (pausa por par entre iniciativas), `initiateNeed`/`initiateBelow` (a necessidade que pede companhia),
  `checkEveryMin`, `historyHours`, `spouseAffection`/`spouseTrust` (o que um casal sente desde o começo, lido sem criar laço) e `texts` (motivos gerais com `{actor}`, `{target}`).
- `categories` (menu), `states` (estado do par, o primeiro que casa: casados, muito próximos, amigos...; olha o que a outra pessoa sente) e `mood` (nota 0–100 =
  50 + peso × emoção líquida + necessidades pesadas; o rótulo é a primeira faixa que a nota não passa).
- `interactions[]`: `{id, name, category, durationSec, pose, targetPose, requires, accept, effects, onRefuse?, joint?, initiative?, accepted, refused}`.

## Decidir (aceitação)
`requires {affectionMin, trustMin, states[], adultsOnly, reason}` decide se aparece disponível (as que não valem aparecem esmaecidas com o motivo). Valendo, o alvo decide
por `accept {base, terms[{of, weight, from, reason}], refuseReason}`: chance = base + Σ peso × (valor − from), com `of` em `relation.affection|trust|respect`,
`target.mood`, `actor.mood`, `target.need.X`, `actor.need.X`, `target.trait.X`, `recent.<categoria>` (a última interação do par foi dessa categoria, dentro do histórico).
Sorteio pelo RNG semeado do mundo (`ctx.OneShot`): 100 ou mais sempre aceita, 0 ou menos nunca. O termo que mais pesa contra dá o motivo ("está precisando de um banho").
Corpo conduzido por jogador aceita sempre (o jogador se solta com Espaço ou WASD).

## Viver e aplicar
- Recusa: sucesso `outcome: refused` com `note` (frase + motivo); aplica `onRefuse`, grava o par e não ocupa ninguém. Não vale: 409 com o motivo.
- Aceita: `BodyTask{social}` nos dois corpos; quem começou anda até ficar a 0,9 m (NPC sem condução chega na hora); ao fim aplica `effects` (laços de cada lado, necessidades
  em pontos, emoções + memória `LifeEventKind.Social`). Interromper vale a fração vivida (menos de 1/4: nada), e solta os dois.
- Atividade conjunta (`joint {use, partnerUse, joins?}`): os dois usam peças da casa por usos `hidden` do catálogo (sofá, cadeiras, cama); laços e humor valem ao começar. `joins` (#300): os usos por vontade em que o convite alcança o alvo sentado (o abraço chama quem está no sofá, lendo ou no computador); ele larga o uso ao aceitar. O plano do dia chama o cônjuge livre pelo lazer com `invite` (ver TV junto: a sessão a dois retoma cada trecho por `Continue`, sem novo sorteio).
- Iniciativa (`initiative {weight, toPlayer, need, below, affectionMin}`): quem ninguém conduz, com a necessidade abaixo do limite, escolhe pessoa e interação por utilidade + RNG e
  pede pelo mesmo `Start`; `NextWakeMs` o acorda a cada `checkEveryMin`. Ao alcance: a até 3 células, no mesmo andar e **no mesmo prédio de cada um** (#336, AD-295: o
  `Interior` de quem está num cômodo e a célula de quem anda pela casa no térreo valem igual, para NPC e jogador; a parede de fora separa); quem vai até o outro fica numa célula livre ao lado, por dentro.
- Na hora de deitar (#369, AD-315; `initiative.bedtime {base, terms, waitMin, below, durationMin, shortMin}`; #393: dura ~15 min, menos se a folga até o turno for curta, e `actor|target.slack` pesa a manhã): quem vai para a cama em casa propõe a atividade a dois (o carinho) a quem dorme com ele, acordado no
  mesmo prédio; a vontade é decidida uma vez por noite (termos da aceitação, do lado de quem propõe: humor, afeto, a briga), o outro consente pelo `accept`; ocupado em casa, espera até `waitMin`.
  O mesmo caminho para NPC e corpo livre do jogador (`SocialInteractions.TryBedtime`).
- O par guarda a última interação (`Relationship.LastSocial*`) para o histórico, a frase da relação e o aviso curto.

## Contrato (só aditivo)
Oferta `person`: `social:[{id,name,category,categoryName,available,reason,seconds}]`, `relation:{state,stateLabel,affection,trust,mineAffection,mineTrust,mood,moodScore,last,lastMs}`;
verbo `social:<id>`. Resposta da interação: `outcome`, `note`. Pose: `busy.{with,initiator,partnerPose}` e `social` (último fato). Ficha: `socialNote`, `socialBusy`. Interior: `social` no ocupante.

## Cliente
`social_menu.gd` ("Interagir ▸" → categorias → interações; esmaecida diz o motivo), `relation_panel.gd` (afeição, confiança, estado, humor, último fato), gestos novos
(`hug`, `kiss`, `laugh`, `argue`, `plead`; pose desconhecida cai em `talk`) em `npc_actor.gd`, o par se vira um para o outro (`app.gd`, `interior_view.gd`).
Fora desta fatia: conversa por IA com o catálogo (M7), vizinhos, interação com mais de duas pessoas, gestos com animação própria (#254).

## #261: de longe, sentado e junto até o fim
- **Alcance** (`rules.approachM`, 8 m): a pessoa aparece no menu social com linha de visão (`SocialInteractions.InSight`: mesma cidade, andar e prédio, sem parede no caminho reto pela regra do chão do passo). De longe a oferta
  vem **sem verbos** (só o menu); ao escolher, quem começa anda até ela (`Walk`, busca em largura pelas portas) e o gesto só começa ao chegar; o parceiro fica parado e ocupado até o fim, nos dois corpos.
- **Com um móvel em uso**: `compatibleWithUse: true` na interação (bater papo, piada, elogio, queixa, desculpa) vale com quem começa sentado (efeitos na hora, o uso segue) e com o alvo sentado (quem começa anda até ele, o alvo segue no móvel).
  As que pedem corpo livre (abraço, beijo, briga): quem começa **levanta antes** (como no Sims); com o alvo no móvel a interação some com o motivo `texts.targetUsing`.

## #267: a briga custa
`argue`: o alvo perde 14 de afeição e 9 de confiança, quem brigou 6 e 4; `apologize` devolve só 4 e 2; o momento "Brigou com {other}" dura 3 dias (ver [moods-and-aspirations.md](moods-and-aspirations.md)).

## #268: social com custo
Termos de aceitação novos (dado, `social.json`): `again.{min}` (a última interação do par foi esta mesma, aceita, há menos que isso: "já elogiou agora há pouco"), `recent.{categoria}.{min}` (a última foi dessa categoria dentro da janela) e
`actor|target.moment.{id}` (vive o momento: a briga de `quarrel` dura dias e trava abraço, beijo, papo e piada até as pazes). Elogio e abraço deixaram de ser certos (base menor). `Social.rules.call`: quem está num móvel e impede o
gesto pode ser **chamado** (`verb: call`): o motor sorteia pelos mesmos termos (afeição, humor, sono, briga) e ele levanta ou recusa com o motivo; a opção traz `canCall` e `freeAtText` ("hoje às 08:12") para "Esperar terminar".
- **Desculpa tem motivo (#246, AD-237)**: `apologize` parte de −15 e soma +60 quando o alvo tem o momento `quarrel` (`target.moment.quarrel`): sem briga é quase sempre recusada ("não vê motivo para desculpas ou ainda está magoado"); depois da briga, aceita rende afeto e "Fez as pazes".

## #272: visitas (AD-245)
Termos novos de aceitação (dado): `mine.affection|trust` (o que quem começa sente pelo alvo) e `actor.trait.{personalidade}`. O bloco `rules.visits` decide quem visita quem e como o morador reage (campainha, receber, mandar embora, primeira impressão): ver [neighbors-and-visits.md](neighbors-and-visits.md).

## #455: as falas da conversa vêm do motor (AD-342)
`Social.dialogue {max ≤ 9, lines, texts}` (`DialogueOffers`): o que o jogador pode dizer na conversa, só sob pedido (`GET /players/{id}/dialogue/{npc}`), sem sorteio. Cada fala tem o texto,
a interação do catálogo que dispara (ou nenhuma: só conversa) e quando aparece: `topic` de lista fechada (`hungry` pela meta de fome, `job` sem emprego e com vaga onde a pessoa trabalha, `owe`/`owed`
pela dívida do aperto, `relative` pelo parente fora de casa que ela conhece, `quarrel` se a última interação a magoou), `states` da relação e `fromHour`/`toHour`. Cheio, ficam a despedida, o que o estado pediu
e o que só a relação permite. Escolher é o `interact` de sempre (kind `dialogue`, verbo = id da fala): validado contra a oferta, faz a interação social (`SocialInteractions.Start`), a candidatura
(`CareerWork.BeginApply`) ou o acerto (`Shortfall.Settle`, a regra da renda); a resposta falada segue pelo provedor de conversa. Sem o bloco, as falas de sempre, só conversa.

## #357: conversa no posto (AD-307)
`rules.work {interaction, cooldownMin, pauseMin 0–30, want, effects}` (`WorkTalk`): quem está com o corpo no posto (cargo no local, `CareerJob.OnPost`) troca umas palavras com o freguês no balcão
(mercado, roupa, remédio) e com o colega do mesmo empregador na pausa do turno. Chance `want` (termos da aceitação), uma por par a cada `cooldownMin` (pelo contato do par, `LastContactTick`; não grava a
"última conversa", que seguraria a visita da noite); aceita, `effects` nos dois e o balcão tira `pauseMin` do tempo trabalhado de quem atende. Ninguém sai do posto. Sem o bloco, nada muda.

## Ver também
- [presence.md](presence.md) — o encontro pendente: ajuda que só acontece com os dois no mesmo lugar (#68, #202)
