# Vida do jogador: personagem próprio × vida tomada (#63, AD-366)

Fase 25 ([phase-25-players.md](../roadmap/phase-25-players.md)). Há dois jeitos de entrar no mundo, e sair
tem consequência diferente em cada um. O motor é o mesmo para jogador e NPC: nenhuma regra nova de
fome, morte, herança ou luto; só o que acontece com o corpo quando ninguém o conduz.

## Os dois jeitos de entrar
| | Personagem próprio | Vida tomada (possessão) |
|---|---|---|
| Como | Criador (`/players/{id}/character`, ADR-0053) | Encarnar alguém que já vivia (`/incarnate`) |
| Marca | `Npc.PlayerCharacterOf = playerId` | nenhuma |
| Vontade | é a do jogador: sem disputa (AD-197f) nem estranheza | disputa de vontade e testemunhas, como antes |
| Ao sair | **sai do mundo** (`AwaySinceMs`) | a pessoa **retoma a própria vida** |
| Quem volta | só o mesmo jogador (outro recebe 404) | qualquer um, pelas regras de posse |

Entrar numa vida do agregado pelo criador (`CharacterCreation.Enter`) é vida tomada: a pessoa já existia.

## Personagem próprio fora do mundo
- **Some do mundo, não do estado.** `IsAlive` é falso enquanto `AwaySinceMs` existe: nenhum sistema o vê
  (mercado, namoro, prédios, testemunhas); sai do índice dos vivos e volta ao reaparecer.
- **O tempo para para ele.** Na volta, `ReturnToWorld` desloca o relógio do corpo pelo tempo fora:
  nascimento (idade), necessidades preguiçosas (fome, sede, sono, social e extras), gravidez e o
  relógio da fome zerada. Ele reaparece **exatamente** onde estava (prédio, andar, célula).
- **Os outros sentem pela força do laço.** A saída é a reação de um desaparecimento, byte a byte:
  procura (`PlayerSearchSystem`), memória, rotina; o emprego é liberado, a casa fica.
- **A política do cenário vale.** `Abandonment = DeclareDead` depois de `DeclareDeadAfterDays`: espólio
  (a dívida sai dele), viuvez, luto, a casa deixa de contá-lo. Ele segue fora, à espera.
  `ReturnToPool` não o devolve ao agregado: ele segue sumido (o jogador pode voltar).
- **Voltar não desfaz nada.** Herança dividida e casamento novo ficam; a volta é um `Returned` com os dias.
- **Saber que voltou é crença.** Ledger canônico `ReturnNews`: a cada hora quem está acordado no mesmo
  prédio, ou na rua a até `SightCells` (8), **vê**; uma vez por dia cada um que sabe conta a um contato com
  chance `NewsTellsPerDay` (0,5), até `NewsDays` (730). Quem ouve tem a reação × `HeardScale` (0,5); só
  quem viu ganha o evento de ajuda no laço. Cada um gera `LearnedAlive` (`viu`/`ouviu`, de quem).

## Vida tomada: a pessoa retoma a vida
Ao sair, o corpo é solto ao motor. Se a resistência da pessoa é `>= Possession.ResumeWill` (10), ela segue
a própria rotina já; abaixo disso fica **atordoada** (`WillContest.Dazed`, parada) e volta a si quando a
vontade se recupera (checada a cada `CheckEveryHours`). Posse plena de admin fica fora desta regra (é
outra coisa, AD-197e; quem repara e quem trata: [possession.md](possession.md)). Trocar de corpo (`/switch`) segue como era: o jogador não saiu do jogo.

## Reiniciar a API (#542, AD-382)
O save guarda o corpo conduzido, mas num processo novo ninguém está do outro lado: ao abrir um mundo do disco (subir a API
ou carregar um salvo) todo corpo conduzido sai pela regra da saída acima, como comando `Release` no registro. `playersPresent`
é 0 até um cliente encarnar. O cliente que sobreviveu ao reinício recebe 401 da sessão velha e deixa de conduzir: "Voltar
como Ana" pede sessão nova com a mesma identidade e o corpo volta (o próprio, onde estava). Testes: `RestartPresenceTests`.

## Espectador e pausa
O espectador não tem superfície de escrita: o cliente desliga encarnar e criar ("Só assistir") e vê a
verdade do mundo (não a crença de ninguém). Com a pausa de admin todas as rotas `/players/*` de escrita
respondem 409 (teste de reflexão sobre as rotas e teste de mutação).

## Sem o subsistema
`Players.Enabled = false` (`LW_AD196=off`): ninguém é marcado e o logout é o de antes
(`LogoutKeepsLife` ou `Disappearance`). Mundo sem jogador: os mesmos bytes de antes (teste).

## O critério reescrito (contradizia a decisão 1)
O antigo "logout idêntico ao desaparecimento do motor por 10 anos" não vale para quem **não envelhece**.
Passou a ser: (1) a reação dos outros no instante da saída é byte a byte a do desaparecimento; (2) após
10 anos fora, idade, necessidades e lugar são os do instante da saída enquanto o mundo envelheceu;
(3) o replay de sair e voltar reproduz o hash; (4) a pessoa possuída retoma a vida (não congela).
Testes: `PlayerLifeTests`, `PlayerAbsenceTests`, `PlayerIncarnationTests`. Entre dois processos (#544, AD-376): o
`player-hash` toma uma vida e sai (ela retoma a vida) e cria o próprio e sai (ele some); os dois dão o mesmo hash.
Quem conduz decide (#923): o motor não o faz emigrar, casar, separar-se, ter filho, largar o emprego, emprestar, empenhar a oficina, mudar de casa nem acolher. O noivo
espera pela pessoa conduzida o que a [paciência dele](engagement.md) der (#1186), avisa e desiste; solto o corpo, vale a regra de todos.

## Respostas da API
- Logout: `{npcId, playerId, disappearedAtMs?, away, dazed}` (`shape.player-logout.json`).
- Encarnar o próprio personagem fora: `returned` (`shape.player-return.json`): `daysAway`, `ageYears`,
  `declaredDeadDaysAfter?`, `declaredDeadBy?` (a comunidade da cidade, pela lei do cenário), `employed`,
  `mourned`, `remarried` (com quem), `know`, `stillUnaware`. Só leitura (`ReturnReport`).

## Cliente (Godot)
Ao sair com o próprio personagem: o texto diz que o tempo parou para ele e o botão "Voltar como Ana".
Ao voltar: o painel da volta (popup, o mundo espera), montado só com o que o motor devolveu. A pausa
no modo jogador diz quem pausou. Testes: `client/godot/tests/test_player_life.gd`.

## O corpo sem ordem se cuida (#908)
Vale para a vida possuída; o personagem próprio espera a ordem (`player-choices.md`, #1187).
Conduzido e sem ordem ("à toa"), o corpo decide como um morador quando a sede, a fome ou o sono ficam
urgentes: a água da casa ou da fonte, a despensa, a compra paga, a cama (`BodyCare`). Não trabalha, não
conversa, não usa poder nem furta. Começa 10 min de mundo depois da última ordem; uma ordem o para na hora.
Sem água nem comida ele morre como qualquer um. Onde o catálogo de necessidades o atende pela casa, vale a
regra do catálogo; sem casa que o atenda, ou preso longe dela (o vaso e o banho também chamam), vale esta.
No catálogo, quem não tem teto segura a bexiga e a sujeira (humor, vergonha e laço) até a linha em que o dado
tira saúde; aí se alivia na rua e se lava no rio a pé ou com a água que sobra, que busca na banca ou no poço (sem moeda: `washing-without-a-home.md`, #1223). Uma ordem que segue em curso
(Trabalhar, Comer) não é "sem ordem". Na luta e na forma que acaba ele fica, salvo pelo que mata (`player-combat.md`, #958). Nada novo é gravado.
Quem não tem domicílio (chegou de fora, é cópia de alguém), conduzido ou não, ganha na primeira necessidade
urgente um só dele, sem teto (`SoloHousehold`), que some quando casa. Se um jogador o conduz, o motor não o muda
de cidade, não lhe ergue nem compra casa, e não o devolve ao agregado; sem teto, a pensão o acolhe se puder pagar
(`lodging` em `GET /players/{id}/time`: o cliente diz onde mora e quanto paga). Sem teto, ele só ou com a
família também ocupa casa vazia, de graça; a obra, só se outro adulto a encomenda e paga sem a carteira dele (`BuildWorks`, #1065).
`GET /players/{id}/time`: `danger` (sede e fome na linha que acorda quem dorme; noite ao relento abaixo de
zero) e `loss` (de quem, a causa e a frase: "morreu de sede"). O cliente só mostra. Testes: `BodyCare908Tests`.

## Custo
Sem jogador nada roda (o ledger é nulo; o evento `news` só existe depois de uma volta). `compare-simulation-cost.sh`
contra a `feat/gameplay` (831420dd), 3 rodadas alternadas: CPU 2,167 → 2,092 µs/NPC-tick (0,97), alocação
60 668 → 60 669 B/tick (1,00002). Controle A/A da base: CPU 1,13 (ruído da máquina dividida), alocação 1,0.

Fora do escopo: autenticação e multiplayer (#511).
