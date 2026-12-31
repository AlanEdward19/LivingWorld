# Necessidades como dado (#147)

As necessidades de uma pessoa são dado do cenário: o bloco `NeedCatalog`. Quatro são do corpo (`hunger`, `thirst`, `sleep`, `social`) e a fisiologia
delas é do motor; as outras são **de dentro** e o motor não conhece nenhuma pelo nome: só o que o dado declara.

## O bloco

| Campo | O que diz |
|---|---|
| `MinAgeYears` | idade a partir da qual as de dentro existem |
| `ReviewDays`, `MoodDays` | de quantos em quantos dias a pessoa relê os estados (4) e a falta pesa no humor (8) |
| `PantryDaysFull`, `FriendsFull` | dias de comida por pessoa que valem despensa cheia (4) e amigos que valem o máximo (3) |
| `ColdDegreesFull` | graus de frio sentidos em casa, já com a roupa, que valem `Cold` = 1 (ausente: 10) |
| `VenueLocationTypeIds` | tipos de local de trabalho que são lugar de lazer (a taverna, o salão) |
| `Needs[].Id`, `DecayPerHour`, `Weight` | nome, queda por hora (0 a 100 pontos) e peso na decisão |
| `SatisfiedBy[]` | o que enche (ou gasta, negativo): `Action`, `Place` ou os dois juntos; `Object` da casa; `State`; `Company` |
| `Low`, `Initial` | a linha abaixo da qual pesa (na proporção do que falta) e o nível de partida |
| `Actions` | pontos de utilidade por ação |
| `Places` | peso somado a cada destino do tempo livre (`Home`, `Square`, `Market`, `Friend`, `Stroll`, `Venue`) |
| `Variety` | pontos contra repetir no tempo livre o que se acabou de fazer |
| `HoardGain`, `AvoidsHarmers`, `OwnAppeal`, `SkipsWork` | guarda mais comida, evita quem lhe fez mal, procura os seus, pode deixar o turno |
| `Name`, `Color`, `Alert` | o nome, a cor da barra e o aviso na ficha da pessoa (sem `Name`, a ficha não a mostra) |
| `Mood` | a emoção (AD-138) que cresce por dia enquanto falta |

Estados (`State`, de 0 a 1): `Fear`, `Shame`, `Grief`, `Harm`, `Famine`, `Pantry`, `Homeless`, `Family`, `Friends`, `Skill`, `Owner`, `Respect`, `Employed`,
`Parent`, `Retired`, `Grandparent`, `Teaching`, `Caregiver`, `Cold`, `Shelter`. Companhia (`Company`): `Anyone`, `Own` (os seus) e `Visit` (quem veio à casa dela). O lugar `Held` é a
cela, o cativeiro, o asilo e o esconderijo, onde quer que fiquem. As do corpo só aceitam queda, peso e a ação que o motor já usa. Todo erro é na borda e nomeia o campo.

**Formato antigo:** `HungerDecayPerHour` e os outros três campos soltos seguem valendo. Declarar só as quatro no catálogo dá o mesmo mundo, hash a hash; sem
o bloco nada novo é lido nem gravado. Os dois ao mesmo tempo só valem se disserem o mesmo.

## As dos mundos do menu (`scenarios/catalog/default-needs.json`)

| Necessidade | Enche | Gasta | O que muda quando falta |
|---|---|---|---|
| `safety` | casa, despensa cheia | medo, mal sofrido, fome lembrada, sem-teto, casa fria, abrigo | fica em casa, longe de quem lhe fez mal, guarda mais comida |
| `belonging` | conversar (mais com os seus), família, amigos, estar no largo | tempo | conversa mais, com os seus |
| `esteem` | trabalho, ofício, ser dono, respeito | vergonha | aparece no largo e na casa de conhecidos |
| `purpose` | trabalho (um dia de turno cobre o dia), filhos em casa | tempo | sai de casa: falta sobretudo a quem não tem emprego (o cargo de carreira conta) |
| `rest` | dormir, ficar parado (mais em casa) | trabalho | descansa depois do turno; exausto, pode perder o dia |
| `leisure` | largo, passeio, conversa | tempo | procura gente, vai ao largo ou passear e não repete o que acabou de fazer; em casa, não troca a conversa por ficar parado |

**De onde vêm os números:** as quedas, os pesos, as linhas e os quatro limites acima são **calibrados**, não tirados de fonte: foram escolhidos medindo o dia da
vila (um turno cobre o dia de propósito, uma noite de sono cobre o descanso, a semana sem largo pede largo), com ablação por necessidade e várias sementes. A
fisiologia (fome, sede, sono) segue a do motor.

**Com o calendário (#149)**, o domingo e a festa no largo enchem quase todo o lazer da semana: a falta aparece em quem não vai (o de turno, o de luto, quem cuida de
criança pequena) e na vila que não tem folga. Os pares do lazer são medidos nela.

O sci-fi de teste declara outras (`open-space`, `crew`), com um local do cenário como lugar de lazer. O `sandbox-casal` tem catálogo próprio (#255) e não usa este.

## Quem não leva a vida de todo dia

- **Preso, sequestrado, asilado ou escondido:** a cela não é casa nem largo. Segurança e pertencer caem a cada hora, e a rotina não corre lá: ninguém sai para atendê-las.
- **Quem parou de trabalhar porque o corpo não dá mais (#151):** o que já tinha de propósito e estima fica. O neto criança em casa, ensinar a criança que mora ali, cuidar
  de alguém e a visita que chega os enchem.
- **O corpo que o jogador conduz:** o nível corre e aparece na ficha (`catalogNeeds` e `needHint`), mas a falta não escolhe ação, destino nem dia de trabalho por ele.

## Como roda

- O nível é de cada pessoa (`Npc.InnerNeeds`), em milésimos, e é acertado quando ela já ia despertar: o tempo que passou × a taxa da ação e do lugar em que estava.
  Nenhum passo por tick, nenhum despertar novo, nenhuma alocação por acerto.
- Os estados são lidos a cada `ReviewDays` dias de cada pessoa, num despertar que ela já teria, ou no despertar seguinte ao que ela viveu (um furto, uma perda).
- A falta pesa no humor na leitura, pelos dias inteiros que passaram desde o último acréscimo (`NeedLevels.MoodMs`), quando já somam `MoodDays`: reler mais vezes não
  cobra duas vezes o mesmo dia, e a conta recomeça quando nada falta.
- A decisão lê primeiro um bit por necessidade baixa: com tudo em dia, é uma comparação.
- Na decisão urgente o puxão é um termo da utilidade (`InnerNeed`, visível no rastro) abaixo do teto de `CriticalBodyOverridesLeisure`: lazer não mata de fome.
- Luto e vergonha que recolhem a pessoa vêm antes: recolhida, ela não sai por lazer.

## Medir

`LW_NEEDS_ARMS=off,on,leisure LW_MEASURE_OUT=arquivo bash scripts/test.sh --project longrunning --filter NeedsReport` compara os braços por seed (`off` sem as de dentro; um id, sem
aquela). `LW_MEASURE_NEEDS=1` liga o catálogo no `MeasureHarness`.

## Ver também
- [behavior.md](behavior.md): a decisão em que elas entram
- [inner-life.md](inner-life.md): as emoções que elas alimentam
- [needs-and-objects.md](needs-and-objects.md): o catálogo da casa do sandbox
