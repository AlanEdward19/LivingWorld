# Depois do golpe e da morte (#1188, #1460, #1461)

Tudo só no passo fino (com alguém olhando) e só para quem está na cena: a pessoa abalada acorda de segundo em segundo, e o corpo e o túmulo são registros
parados que só eventos agendados mexem. De hora em hora o mesmo acontece sem o caminho à vista.

## O abalo (`CombatState.Shaken`, `Players/Aftershock.cs`)
- **Quem apanha** larga o que fazia e corre, revida, chama, se encolhe (sem para onde fugir), tira satisfação ou fica de olho em quem bateu, conforme o
  temperamento, a força, a idade e quem bateu. O golpe de criança assusta metade e rende uma bronca. Dura de 40 s a uns minutos, na medida da dor e dos nervos.
- **Não volta ao posto** nesse dia quem saiu muito machucado ou assustado: a chance cresce com o dano. Come, dorme e fala como sempre, e vai para casa.
- **Quem está perto e vê** (15 m, até 12 pessoas): olha, acode ou foge; guarda a lembrança (`SawViolence`) e, se gosta de quem apanhou, desconfia de quem bateu.
- **Não corre** quem está de cama, no colo ou ainda não anda: encolhe-se. Quem tem a criança no colo reage por ela e foge com ela.
- Vale para morador contra morador. Quem um jogador conduz decide por si.
- Na tela: `combat` e `combatWith` do observável (`Scenes/combat_pose.gd`).

## O corpo no chão (`Players.Dead`, `WorldState.LyingDead`)
| Campo | Efeito |
|---|---|
| `Hours` (24) | o prazo no chão; 0 = some na hora |
| `TakeAfterMinutes` (60) | antes disso ninguém se dispõe a levá-lo |
| `CityAfterHours` (12) | sem ninguém perto, a cidade manda alguém de até 300 m |
| `MaxGraves` (200) | quantos túmulos o mundo guarda; o mais antigo se perde |
| `Rites` | `{CultureIds?, Marker, Wake}`: a marca (`mound`, `wood`, `stone`, `cairn`) e se há velório; o primeiro que serve vale |

- **Onde**: no ponto em que o motor tinha a pessoa, virada pelo golpe. Dentro de casa, no andar e na célula.
- **Quem acha** (uma vez cada um): quem gostava dele vai até o corpo, ajoelha e chora; alguém chama os outros; a criança e o medroso fogem; os demais param
  e olham. Quem esperava a notícia da morte fica sabendo ali.
- **Quem o matou** não o «acha», nem o estranho que viu: o morador que matou foge dali ou, se lhe pesa, chama alguém; nesse dia não volta ao trabalho.

## Do chão à terra (`WorldState.Burials` e `Graves`, `Players/Burials.cs`)
1. **Levado** (`BodyTaken`): um adulto livre, da família primeiro, anda com ele nos braços. Um corpo por pessoa. Se lhe
   batem, ou outra coisa lhe toma o tempo, o corpo fica ali e outro vem buscá-lo a pé.
2. **Velório**: o de `Rhythm.Calendar` ([social-calendar.md](social-calendar.md)), na casa ou no largo, até a hora marcada. Sem costume nem chamado, vai direto.
3. **Túmulo** (`Buried`): em fileiras, junto dos da cidade; o primeiro, no chão aberto mais perto, fora de rua, casa e água. Sem `Rites`: tábua no campo, pedra
   onde há vida moderna, só a terra para quem ninguém chorou.
4. **Sem caminho até lá**: na segunda vez escolhem outra terra a que se chegue; na quarta, ou sem nenhuma, ninguém mais tenta e vale a regra seguinte.
5. **Ninguém o levou no prazo**: a cidade manda alguém e, sem quem possa, enterra-o quando ninguém tem à vista nem o corpo nem a terra; numa terra sem ninguém ficam os restos.

Ninguém ergue nem amplia casa sobre um túmulo, e ele dura mais do que a ficha de quem morreu. Quem volta à vida deixa de ser corpo e de ter túmulo. Só quem morre no passo fino ganha túmulo: nos anos corridos de hora em hora a morte segue sem lugar.
Na tela: `lying` do escopo, com `stage`, `bearer` e `marker` (`Scenes/render/lying_people.gd`, `burial_sights.gd`). Nenhuma ferida aberta, nenhuma fumaça.

## Testes
`Aftershock1460Tests`, `LyingBodyTests`, `Burial1461Tests`; no cliente, `test_combat.gd` e `test_lying_people_1188.gd`.
