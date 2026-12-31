# Humor, momentos, aspirações e desejos como dado (#262, épico #246)

Humor do modo sandbox. O que cada pessoa do mundo quer da vida (ofício, oficina, família, partir) é outra coisa: [life-aspirations.md](life-aspirations.md).

Feliz, irritado, "Banho tomado", "Brigou com Marina", a aspiração de vida e o desejo "Abraçar Marina": **nada disto está no código**. O motor só conhece
mecanismos genéricos (gatilho, peso, duração, empilhar, efeito, condição de desejo); o que cada coisa é vem de `scenarios/catalog/moods.json`,
estendido pelo período (`CatalogExtends: [..., "moods"]`). Reaproveita o que já existe: necessidades do catálogo, interações sociais, psique e metas.
Decisão: AD-228. Sandbox: [sandbox.md](sandbox.md).

## O bloco `Moods` (`MoodCatalog`)
- `rules`: `scorePerWeight` (pontos da nota de humor por ponto de peso), `psycheWeight`, `wishSlots`/`wishHours`/`wishPoints`, `rewardMoment`, `goalUrgency`, `calm`.
- `emotions[]`: `{id, name, icon, face?, psyche?, color?}`. `face` é a emoção da psique que o rosto do boneco já sabe desenhar (joy, grief, fear, anger, shame,
  loneliness); `psyche` liga a emoção da psique a esta (a força dela entra na disputa pela emoção dominante); `icon` é o nome do rosto desenhado pelo cliente.
- `moments[]`: `{id, name, emotion, weight, durationMin, stack?, maxStack?, trigger, effects?}`; `name` pode citar `{other}` (quem causou).
- `aspirations[]`: `{id, name, text, affinity:{traço: peso}, milestones:[{points, name, moment?}]}`. `wishes[]`: `{id, text, fulfill, when?, target?, weight, points?, aspirations?, reward?}`.
- #534 (AD-385): `nameFemale` (emoção, momento, marco) e `textFemale` (desejo) são a forma da mulher ("Tranquila", "Elogiada por {other}"); sem ela vale `name`.
- Referência a uso, interação, categoria ou necessidade que o cenário não tem fica inerte (um cenário que troca o chuveiro não perde o catálogo); emoção, momento,
  aspiração e o vocabulário do motor (ação, fato da vida) são validados com o caminho do campo.

## Gatilhos genéricos (`trigger.kind`)
| kind | quando | guarda estado? |
|---|---|---|
| `use` | uso do catálogo termina por inteiro (interromper não conta) | sim, com prazo |
| `action` | ação do motor concluída (`Sleep`, `Eat`), de NPC ou jogador | sim, com prazo |
| `social` | interação aceita ou recusada (`interaction`/`category`, `result`, `side`) | sim, com a outra pessoa como causa |
| `life` | fato da vida (`LifeEventKind`: `Hired`, `Violence`...), pela psique | sim |
| `state` | enquanto a necessidade (ou, #264, a beleza do cômodo: `ambient`) está abaixo/acima de um nível | **não** (lido na hora) |
| `reward` | só o motor dá (desejo cumprido, marco) | sim |
Empilha (`stack`) até `maxStack`, senão renova. Os de evento ficam em `Npc.Moods` (no snapshot e no hash só se existe); expiram na leitura, sem passo por tick.

## Efeitos reais (coesão)
- **Nota de humor**: a soma dos pesos × `scorePerWeight` entra na nota (`SocialInteractions.Mood`) que os termos `target.mood`/`actor.mood` do catálogo social já
  leem: humor ruim derruba a chance e dá o motivo da recusa ("não está de bom humor").
- **Rendimento**: `effects.useRate` multiplica o que os usos de objeto sobem (`ObjectUsage.Apply`: "Bem descansado" 1,15; "Exausto" 0,85).
- **O que escolhe fazer**: `effects.socialBias` (categoria → fator) pesa na utilidade da iniciativa social do NPC (`TryInitiate`): quem brigou puxa mais o que é mau.
- **Rosto e postura**: a emoção dominante (momentos + psique) dá `dominantEmotion` do observável quando a psique não manda nenhuma; o cliente já traduz em rosto e postura.

## Aspiração e desejos
- **Aspiração** (sem estado): a que mais combina com a personalidade (soma de peso × (traço − 50)/50; empate pela ordem). Pontos de satisfação em `Moods.Points`;
  cruzar um marco dá o momento dele e entra em `recent`.
- **Desejos** (`wishSlots` por vez, `wishHours` de vida): sorteados de hora em hora (RNG semeado do mundo) entre os que o estado permite (`when`: necessidade, cônjuge),
  com peso ampliado (`aspirationBoost`) para os da aspiração; `target` `spouse|housemate` liga a uma pessoa. Cumprem-se pelo mesmo vocabulário dos gatilhos
  (`use`, `action`, `social` aceita com a pessoa certa, `state` lido de hora em hora): +pontos, momento de recompensa e `recent` (aviso do cliente).
- **Metas**: cada desejo ativo é uma meta `wish.{id}` (urgência baixa) em `PlayerGoals`; `GET /players/{id}/goals` traz `mood`.

## Contrato (só aditivo)
Ficha: `mood {score, label, emotion, emotionName, icon, face, color, moments[{id,name,emotion,weight,count,remainingMs,cause}], aspiration, aspirationName, points, done,
nextMilestone, nextMilestonePoints, wishes[{id,text,other (id real do alvo, −1 sem alvo),sinceMs,expiresMs,points}], recent[{id,text,atMs,points,milestone}]}`; omitido sem catálogo. Metas: `mood` igual.

## Cliente
`player_frame.gd`: rosto + emoção + ação na mesma linha ("Feliz · Parado") e a lista de momentos ("Bem descansado +2 · 3 h"); `goals_panel.gd` (J): aspiração com o próximo
marco, desejos com a recompensa e o último cumprido; `player_hud.gd`: aviso "Desejo cumprido: ... (+10 pontos)". Rostos em `need_icon.gd`. Passos de captura: `mood` (humor, momentos e desejos do corpo e da outra pessoa) e `dowish` (cumpre o primeiro desejo social).

## Fora desta fatia
Cômodo sujo (a beleza do cômodo já é medida, #264: gatilho `state` com `ambient`, ver [buy-and-build.md](buy-and-build.md)); desejos de emprego e dinheiro (sem carreira); aspirações que mudam a vida (casar, filho).

## #267: humor com consequência (AD-234)
Tudo em `Moods.rules`/`emotions`/`moments`, mecanismos genéricos em `MoodMechanic`: `scoreSwing` (amplitude máxima dos momentos na nota, curva suave: a nota não satura em 20 min), `emotionCap` (teto da soma por emoção),
`falloff` no momento (repetir o mesmo, ainda vivo, vale `falloff` do anterior), `scoreMin`/`scoreMax` na emoção (a nota acompanha a dominante: "Irritado" não convive com "Radiante"), `trigger.minShare` (fração do tempo do
catálogo que o uso durou: comer à mesa sem fome dura um minuto e não rende momento nem desejo), `wishDailyPool` (quantos desejos valem por dia, embaralhados pelo RNG do mundo) e `wishCooldownHours`. Brigar custa
(`argue`: -14 afeição e -9 confiança do alvo, -6/-4 de quem brigou; `apologize` devolve +4/+2) e o momento "Brigou" dura 3 dias; o peso das necessidades na nota é 4/4/2/4/4/2 e `valenceWeight` 28 (social.json).

## #268 (AD-235)
`trigger.needs` (id de momento): o momento só nasce em quem vive esse outro agora; "Fez as pazes" exige "Brigou" (pedir desculpa sem briga rende só o efeito do social).

## #268: humor com teto e beleza esperada
`scorePerWeight` 2,2 e `scoreSwing` 16 (`moods.json`) e "Radiante" só a partir de 80 (`social.json`): banho, abraço e elogio em 30 min dão "Bem", não "Radiante". `Home.rules.expectedBeauty` (dado, por tipo de cômodo): o gatilho
`ambient` mede a beleza do cômodo menos a esperada (`RoomBeauty.RelativeAt`), então o banheiro de vaso e chuveiro não é "Cômodo feio −1"; `RoomBeautyView.expected` expõe o número.
## #268: necessidade crítica
`NeedCritical` (`home-life.json`): limiar por necessidade (de sempre ou do catálogo). Abaixo dele o corpo conduzido recebe o aviso `need-critical` (em `Careers.rules.stopKinds`: o cliente desce o tempo a 1×) e, com o
livre-arbítrio ligado (padrão do dado; `career.freeWill`, comando `interact will freewill:on|off`) e sem ordem do jogador (nem luta nem forma que acaba: `player-combat.md`, #958), se cuida sozinho (`ObjectUsage.TryCritical`: usa o móvel da casa que mais sobe a necessidade).
## #270: aspiração que fecha em 3 dias (AD-240)
Marcos de aspiração em 20/50/100 pontos (antes 30/80/150; `wishPoints` 10): o casal que só vive (sem o jogador mandar) já cumpre desejos e cruza o primeiro marco em 72 h (`Playtest7Tests`).

## #271: balão sobre a cabeça (AD-242)
A ficha do NPC (`/npcs/{id}`) traz `thought` (`PlayerTasks.ThoughtOf`) e o HUD (`player_hud._balloon_for`, a cada 2 s) o aplica ao corpo e às pessoas da casa, na rua ou dentro (`actor_of`); o ocupante do interior (`InteriorOccupant`) também traz `thought` (o que o motor diz que faz: `PlayerTasks.Of`, uso, conversa ou "Indo: ...") e `mood` {name, icon, color} (a emoção dominante do catálogo). `npc_actor.set_thought` desenha duas linhas de tamanho fixo (texto e "● Humor" na cor do catálogo), só para quem tem o que dizer e só quando o texto muda; some de longe, na 1ª pessoa e sem o que dizer. Sem tarefa, o texto é o rótulo que o motor serve para a ação (à toa não leva balão).

## #273: o humor diz a causa (AD-244)
`mood.reason` (ficha): o momento mais pesado da emoção dominante; senão o mais pesado do lado da nota; senão a necessidade mais baixa abaixo de `Moods.rules.needReasonBelow`, no texto de `needReason` ("{need} baixa ({value}%)"). O cliente só escreve "Tenso, por Bexiga baixa (14%)". Nome de habilidade: `skillName` das carreiras (`CareerCatalog.SkillNameOf`), não mais "Ofício".
