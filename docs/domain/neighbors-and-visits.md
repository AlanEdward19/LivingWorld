# Vizinhos, visitas e a casa que cresce (#272, rodada 10 do épico #246)

O sandbox deixou de ser só o casal: três vizinhos vivem por conta própria e **o motor decide as visitas** (quem toca a campainha, quem recebe, quem vai embora). Nada disto está no
código: as famílias são do período (`sandbox-casal.json`), a decisão, os efeitos e as frases são `Social.rules.visits` em `scenarios/catalog/social.json`. Decisão: AD-245. Ver
[sandbox.md](sandbox.md), [social-interactions.md](social-interactions.md), [buy-and-build.md](buy-and-build.md).

## Vizinhos (dado do período)
- `AuthoredHouseholds`: **Helena e Marcos** (casados; Marcos no escritório, Helena na escola, `CareerStart`) e **Dona Lúcia** (67, sozinha, aposentada e sociável), cada família na própria casa
  em lote vizinho (a casa, a mobília do catálogo e a planta saem do motor como as do casal). Moram a 25 a 35 m do casal (#468: ruas e lotes em metros reais); sem jogador, vivem como o parceiro: comem, dormem, trabalham, pagam contas.
- Os testes de vida em casa usam `SandboxFixtures` (só o casal e o comerciante): ele corta as famílias a partir da terceira e o `CareerStart` delas.

## A visita (`Visits`, `VisitState` no livro de carreiras)
1. **Decidir** (`TryDecide`, quem ninguém conduz, à toa em casa, no passo fino): dentro de `fromHour..toHour`, com a necessidade `need` abaixo de `needBelow`, humor ≥ `minMood`, sem ter falado com o
   vizinho há `cooldownHours` (a última interação do par), a até `maxDistanceM` porta a porta e com alguém acordado em casa (o jogador ou um NPC); a visita inteira (ida, `stayMin`, volta) cabe antes
   do turno de quem vai e de quem recebe, com a folga `slackMin` (`ShiftLeavesBefore`, a regra da ida à loja; #336). Escolhe o de maior chance `want`
   (termos como os da aceitação, mais `mine.affection|trust`, o que o visitante sente, e `actor.trait.*`) e sorteia pelo RNG do mundo. O sorteio roda nas sondagens do `checkEveryMin` do social.
2. **Andar** (`walk`): sai pela porta e vai **célula a célula** pela mesma rota do chão do jogador (`PlayerWalk.Route`, nada atravessa parede), um passo a cada `CellM / WalkMps` (evento agendado
   `id|seq|v` do `BodyTaskSystem`, nada por tick). Rótulo do dado: "Visitar Dona Lúcia".
3. **Tocar** (`ring`): chega à soleira, avisa. Se o jogador conduz alguém em casa (ou a até `answerReachM` da porta) o aviso `doorbell` chega a ele (som no cliente, o tempo desce a 1× pelo
   `stopKinds`) e a oferta `visit` (receber, mandar embora) é a **primeira da roda**; ele tem `ringWaitMin` minutos. Senão atende o NPC adulto acordado de menor id, depois de `answerSec`, pela chance `welcome`.
4. **Receber** (`inside`): efeitos `welcomed`, e **`firstImpression` se os dois não se conheciam** (conhecer-se), a campainha vira laço; o visitante entra, fica `stayMin` minutos e
   começa `stayInteraction` (bater papo) com quem o recebeu; a cada `hostCheckMin` a estada olha quem a recebeu: saiu (o turno, a rua), foi dormir ou morreu, a visita se despede e vai embora (#286: Dona Lúcia ficou 4,5 h depois que Rafael saiu para o trabalho); o resto o jogador faz pelo menu social. **Mandar embora** (ou recusar): `turnedAway`; depois que a visita assenta, o morador ainda manda embora (`Visits.Dismiss`, oferta `visit` com o verbo `dismiss`, texto `send`, efeito `dismissed` ou, sem ele, `turnedAway`; o visitante sai pela volta de sempre); quem chega ao lado de quem usa um móvel fica numa célula livre fora da pegada (`SideCell`); **sem resposta**: `ignored` ("esperou e foi embora").
   O visitante que **ficou sem resposta** também grava o último contato do par (`NotePair`, playtest 9): sem isto o mesmo vizinho voltava a tocar antes do `cooldownHours`.
5. **Voltar** (`leave`): anda de volta, a decisão da hora o deixa em paz até chegar (`Visits.Holds`); o livro esquece a visita.
- **A casa do outro só pela campainha** (#286): com `Social.rules.visits` no mundo, a folga (casa do conhecido, AD-186/#242) e o passeio não levam ninguém para dentro da casa de outra família
  (`DoorbellVisits`); antes a pessoa entrava e ficava, usando a pia e a TV de lá (semente 11: 390 min). Quem quer ver o vizinho vai pela visita.
- **A parede geminada não se atravessa** (#324, AD-274): o passo à toa também não entra na casa de outra família; antes a célula guardada de quem via TV andava pela parede e, na hora cheia, o corpo caía na casa do vizinho.
- **A hora cheia não levanta ninguém do sofá** (#363, AD-302): a passada horária (`BuildingOccupancySystem`) não tira do prédio quem está no meio do uso de uma peça dele (a TV, a mesa) e o uso ainda corre no próximo passo do mundo; o corpo fica na célula do uso. Quem está em casa sem usar nada, sem dormir e sem trabalhar segue saindo. Como a TV agora dura, o convite de deitar juntos alcança quem assiste por vontade (`joins` do `cuddle`), e a TV a dois deixa o cônjuge ir ao vaso entre um trecho e outro.
- Estado só no livro (`CareerLedger.Visits`, nulo até a primeira: fora do snapshot e do hash); cada fase tem um `Seq` novo e o evento velho sai sem efeito. Replay: mesmos eventos, mesmo hash.
- **Só em casa, a companhia pesa a visita** (#357, AD-307): o passatempo `visit` do plano (`DayPlan.pastimes`) tem `lonely {below 70, perDeficit 2}`: quem está em casa sem ninguém da família acordado ali
  e com a companhia abaixo de `below` soma `perDeficit` × a falta ao peso (passa da TV sozinho); escolhida assim, `TryDecide(planned)` não sorteia a vontade de novo (só escolhe a casa; o escuro segue pesando).
- **Ninguém toca a campainha de quem acabou de acordar** (#289, AD-320): `visits.custom.awakeMin` (120): quem visita e quem recebe (NPC ou o corpo do jogador) precisam estar de pé há esse tempo pelo acordar do ritmo (`Rhythm.AnchorMs`, `Visits.JustUp`); a visita das 05:39 sumiu. Com a madrugada barrada pelo acordar, o escuro pesa menos (`darkFactor` 0,05 → 0,3): a visita de quem mora só vem depois do jantar.
- **Quem atende no meio do jantar volta ao prato** (#407, AD-324): o NPC que atende levanta do que fazia (`Visits.Excuse`), mas o prato servido (`resumes`) fica na mesa (`ObjectUsage.Pause`): ao fim do bater papo a fila o leva de volta ao resto, sem servir outro (antes jantava de novo, inteiro, mais tarde).

## Intenção persistente (#277, AD-249)
Quem toca e não é atendido (ou é recusado por um motivo) **não some**: `VisitIntent` no livro (`CareerLedger.VisitIntents`, nulo até a primeira) guarda quem queria ir, a quem, quantas vezes tentou e o porquê
(`retryNoAnswer`, ou o motivo da recusa). `Social.rules.visits.retry` `{afterMin 90, maxTries 3, memoryHours 24} (#281: sem `untilHour`; o escuro só baixa a chance, `custom.darkFactor`)`: passados `afterMin` da última, `TryDecide` volta a tentar esse
vizinho sem esperar a vontade de companhia (só o humor), ignorando o `cooldownHours`; recebido, a intenção sai. Vencida (3 tentativas, depois das 20 h ou um dia) vira **desistência com o motivo**
(`GaveUpMs`, texto `retryGaveUp` ao jogador se ele é o morador) e a decisão geral não escolhe esse vizinho por `memoryHours`. O `dismissed` do dado passou a ser lido (antes caía em `turnedAway`).

## Ir visitar (o jogador)
- A porta de **outra casa** oferece `ring` ("Tocar a campainha", texto do dado) no lugar de `enter`; só quem foi recebido entra. `Visits.Ring`: o NPC acordado em casa decide pela chance `welcome`
  (humor, sono, o quanto gosta, personalidade, briga); recebido, o corpo anda até a soleira e entra (o "ir até" da porta própria) e valem `welcomed` + primeira impressão; recusado, fica fora com
  o motivo do termo que mais pesou; sem ninguém, "Ninguém atendeu". O jogador **só controla o casal** (trocar de corpo continua só no domicílio, G).

## Frequência (playtest 9)
O casal começa com a necessidade de companhia perto de 100 e ela cai 1 por hora: com `needBelow` 80 ninguém tocava a campainha no 1º dia. Agora `needBelow` 90 e janela 10h–21h (os vizinhos só estão
em casa à tarde): nos 3 primeiros dias de 3 sementes foram 14, 10 e 9 visitas no mundo (antes 7, 4 e 4), ao menos uma no dia 1 (`Round11Tests`). Textos sem gênero ("foi embora sem entrar", "abriu a porta e recebeu {actor}").

## Dados (`Social.rules.visits`)
`fromHour`, `toHour`, `need`, `needBelow`, `minMood`, `cooldownHours`, `maxDistanceM`, `answerReachM`, `ringWaitMin`, `answerSec`, `stayMin`, `hostCheckMin`, `slackMin`, `stayInteraction`, `want`, `welcome` (aceitação por
termos), `welcomed`, `firstImpression`, `turnedAway`, `ignored` (efeitos) e `texts`. Referência quebrada (`stayInteraction` inexistente, termo desconhecido) recusa o cenário com o caminho do
campo (`Social.rules.visits.want...`). Sem o bloco, o mundo não tem visitas e nada muda.

## Cliente (só o que o motor diz)
O visitante é uma pessoa do mundo que anda até a porta; a linha "Receber … / Mandar … embora" é a oferta `visit` com os textos do dado (`menu_entries` lê `uses`); o aviso `doorbell`
(`E: Atender a porta`) toca `bell` (duas notas suaves geradas por código, `feedback_synth.gd`); a porta alheia mostra o texto de `ring`. Passo de captura: `waitbell:S`. Recebido, o motor põe o corpo no prédio antes de ele cruzar a porta: o cliente relê a pose (até 40 s) e a casa em foco aceita a soleira (célula colada
na planta), então a câmera de dentro acompanha. Quem está perto do corpo (o visitante) também ganha o balão de ação e humor (`guests_of`).

## Ampliar a casa (#264, #272)
`extend:x:y[:w:h]`: um **anexo** de até 12 células de uma vez, tudo ou nada, a primeira célula que falha recusa dizendo qual e por quê (encostada na casa, rua, outro prédio, frente da porta, tamanho
máximo, `maxExtraCells`); preço `Home.build.cell` por célula, pago à loja (sem dinheiro: "falta dinheiro: a ampliação de 2 células custa 12"). A célula nova **se junta ao cômodo vizinho**:
ampliar o banheiro faz a banheira caber sem tirar a pia; com parede e porta (`wall`, `door`) o anexo vira cômodo novo (a porta primeiro: o motor nunca prende o anexo). No cliente, a ferramenta
"Ampliar a casa" ganha largura e altura (1 a 4) e a marca cobre o anexo.

## Custo
Sem custo por NPC-tick novo no mundo grande: o catálogo social só existe no sandbox e `TryDecide` sai no primeiro `if`; os 3 vizinhos custam o que o casal já custa. Medidas em
[client/godot/README.md](../../client/godot/README.md).
