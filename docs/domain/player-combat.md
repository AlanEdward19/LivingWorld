# Combate do jogador (#234, épico #228)

O golpe do corpo conduzido tem alcance em metros, tempo e defesa; quem apanha decide o que faz.
Tudo é do motor: o cliente só anima o que o motor devolve. Código: `Simulation/Players/PlayerCombat.cs`.

## Golpe (`strike`)
- **Alcance**: distância em metros entre os corpos (pose fina de quem anda solto, senão o centro da
  célula de 1,5 m) até `StrikeReachMeters` (2,2 m: toda célula vizinha, até a diagonal). Fora, 400 com a
  distância e o alcance na mensagem.
- **Dentro de um prédio** (#722): contam a célula do cômodo e o andar de cada um; parede, porta fechada ou laje no caminho recusam o golpe, e
  o revide erra. A janela conta como parede (o motor não tem janela que abre); pela porta da rua aberta o golpe passa. Entre duas pessoas na rua vale só a distância.
- **Recarga**: `StrikeCooldownMs` (900 ms) dividido pela capacidade de força do corpo (0,8 a 1,2).
  Antes dela, 409 "ainda se recupera do golpe (faltam N ms)". Recusa não entra no registro.
- Fere pelo caminho da briga (`Violence.Fight`: dano pela força, ferida ou morte, testemunha, mágoa,
  vingança de parente, justiça). `CombatTiming = false` volta ao golpe imediato de uma célula.

## Defesa (`dodge`, `block`)
- Janela curta (`DodgeWindowMs` 350, `BlockWindowMs` 700) e recarga da guarda (`GuardCooldownMs` 1200).
- **Esquiva** evita o golpe com chance `DodgeChance` (0,7) pelo corpo e pelo cansaço (sorteio
  `ctx.OneShot`); exausto (sono < `JumpMinSleep`) não esquiva. **Bloqueio** deixa passar só uma fração
  (`BlockPasses` 0,3 ÷ força do corpo, de 0,1 a 0,9) e baixa a chance de golpe mortal.
- Vale para o golpe que cai dentro da janela no instante marcado (`atMs`), não quando o motor o resolve.

## Reação de quem apanha (só para o atingido)
Decisão pura de traços (aversão a risco, estabilidade, impulsividade), medo da psique, saúde, força
relativa, propensão a briga e cuidado pelo agressor (`PossessionWill.CareFor`); sorteio só desempata ±0,05:
- **Revidar** (forte, corajoso, briguento, sem apego): marca um golpe pendente depois de
  `RetaliateWindupMs` (600 ms; 0,5x impulsivo a 1,5x calmo); o NPC desperta na hora e golpeia pelo mesmo
  caminho (`Fight` com `defense`, sem abrir caso novo) se o agressor ainda está ao alcance, senão erra.
- **Quem acha que você está possuído** (#954): se é violento e não gosta da pessoa, bate só ao alcance do braço, no mesmo andar e sem
  parede. Longe, vai até o corpo a pé, pelas portas e pela escada, atrás de onde o vê (`PossessionPursuit`). Sem vê-lo, só usa o que sabe
  (#1059): onde o viu ou lhe contaram no boato, se há até `Players.Possession.SightingMinutesValue` (60 min); senão o trabalho ou a
  casa, conforme a hora; num prédio, sobe os andares. Não achando, ou passados `PursuitMinutesValue` (10 min), fica de vigia. Se o
  corpo morre, muda de cidade ou sai para o turno longe da vista, ele só o descobre ao chegar. O boato só alcança quem mora com
  ele e está acordado e junto; os outros ouvem ao se encontrarem.
- **Fugir** (fraco, assustado, ferido): afasta-se até 2 células pelas regras de chão do passo do jogador.
  Com extroversão >= 40 e quem se importa por perto (`HelpCare`), **pede ajuda**: o amigo marca revide.
- **Com poder** (#1426, `PowerConduct.Backing`): a força relativa soma o que a pessoa pode usar agora contra aquele agressor (corpo mais
  forte, melhor ataque ao alcance, forma, feitiço). Recarga, energia ou peça em falta e segredo diante de outros não somam; de máscara não
  há segredo. Medo, ferimento e apego pesam igual. Encurralado: quem tem com que se defender revida, quem não tem se encolhe.
- **Humor**: por `mood.struck.minutes` (30) a palavra é «Abalado/Abalada» em todo lugar que o mostra (`SocialInteractions.Said`).
- **Recuar** (apego ou hesitação): 1 célula. Dentro de prédio o NPC não se afasta.
- Consequências: mágoa, relação e psique pela briga; memória do pedido de ajuda e de quem acudiu.

## O livre-arbítrio espera a luta e a forma (#958)
Com o livre-arbítrio ligado, "sem ordem" não tira o corpo conduzido do lugar (`PlayerStance.Holds`) em dois casos:
- **Na luta**: até 60 s (`PowerCombat.DefenseMs`) sem golpe dado nem recebido, com ou sem poder (`CombatState.FightUntilMs`,
  só no corpo do jogador). Acabada a luta ele desperta e cuida do que esperou.
- **Com uma forma que acaba** (gasta energia ou tem prazo: o motor já marcou o fim, `FormUntilMs`). Carregar a reserva também segura (`ChargeFromMs`), até ela encher; assumir um corpo encerra a carga que ele já fazia. A que fica ligada como uma roupa, não.

O corpo ainda reage sozinho ao golpe (esquiva, revide, recuo): isso lê só o botão (`CriticalNeeds.FreeWillOn`).
Vence os dois casos o que o está matando (`PlayerStance.Deadly`): a sede ou a fome na linha de perigo (`TimeRules.CriticalNeedDeficit`);
na forma, também a necessidade do catálogo que já tira saúde e o sono crítico. Isso libera **só o cuidado** (o uso da casa, a volta a
ela e, na forma, com a fome que mata e nada para comer em casa, a ida a comprar comida: `Groceries.Shop(starving)`; dormindo já fora do sono crítico, levanta para isso), não o turno, a compra da semana nem o lazer. Quem ia para casa por vontade para ao apanhar; a andada que o jogador mandou segue.
Vale igual sem o catálogo e para quem se cuida sem casa (`BodyCare`, #908): fica, e só sai para a sede, a fome ou o sono que matam. Testes: `BodyCareWhileHeldTests`.

**Aviso `need-critical`** quando o corpo não se cuida (botão desligado, ou parado numa forma): uma vez por cruzamento da linha crítica.
Acelerando de novo, só volta se a necessidade for atendida e cruzar outra vez (`Npc.WarnedNeeds`, no corpo: o livro só guarda 40 avisos da vila). Com o botão desligado há um
segundo, na hora em que ela passa a tirar saúde (a linha do dado; fome, sede e sono, no zero).

## O que o cliente recebe
- `strike` 200: `outcome` (Hit), `damage`, `lethal`, `reaction`/`reactionMs`, `readyInMs`, `pose`.
- `dodge`/`block` 200: `pose`; `pose.combat` (só para quem já lutou): `strikeReadyInMs`, `guard`,
  `guardMs`, `guardReadyInMs`, `lastIncoming` {outcome Hit|Dodged|Blocked|Missed, damage, by, agoMs},
  `reachMeters`. Os `walk` seguintes trazem o mesmo `pose`: é por ele que o revide chega ao cliente.
- Canal: `{"command":"dodge"}`, `{"command":"block"}`; rotas `POST /players/{id}/dodge|block`.

## Reação dos NPCs na projeção (`npcs[].observable.combat`)
Campo **opcional** (omitido sem briga, sem custo no delta): `retaliate`, `flee`, `callHelp` ou `recoil`, enquanto
`ReactionUntilMs` não passou (`ObservableProjector.CombatOf`, só leitura, sem RNG). Mudar a reação muda o observável.

## Cliente Godot (`client/godot`)
- **Guarda segurada** (#1446): `{"command":"block","held":true}` ergue e renova sem recarga (prazo de 4 s, o cliente renova na metade); `held:false` baixa
  na hora, com um quarto da recarga. Exausto, o corpo não a segura. Sem `held`, a janela curta de sempre.
- **Posição de combate** (#1446, tecla Q, `combat_stance.gd`): só do cliente; armado, o clique golpeia (sem ninguém na mira, só o gesto). Brigar arma sozinho, e
  essa baixa com 15 s de calma; janela, sono e tarefa desarmam.
- **Comandos**: `player_dodge`/`player_block` (ws, como `walk`). O botão direito segura a guarda (renova
  quando o motor deixa) e o clique com ela erguida golpeia; na briga, basta clicar em quem está nela (#1361); **Ctrl** com direção esquiva (#1308).
- **Estado**: `Scenes/combat_view.gd` guarda só o que o motor disse (recarga, guarda, alcance, último golpe recebido, sem repetir).
- **Corpo** (`npc_actor.gd`): golpe em três tempos (antecipação, impacto, recuo); ferida, esquiva, bloqueio e recuo são poses
  distintas; guarda visível enquanto `guard`. Pela projeção: fugir = correr, revidar = golpe, pedir ajuda = gesto de chamar.
- **Retorno** (`feedback.gd`): número de dano **sobre o alvo** só com `outcome` Hit e `damage` > 0; esquiva/bloqueio têm som
  próprio e nenhum número; recusa só o som neutro e o motivo do motor em aviso discreto.
- **HUD**: barra fina de recarga sob a mira, palavra "Guarda", anel de alcance (`reach_ring.gd`) quando a mira está numa pessoa.

- **Impulso e queda** (golpe forte, estouro, batida, vento): [impact-and-speed.md](impact-and-speed.md).
