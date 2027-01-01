# Impacto e alta velocidade

Dois blocos de `Players`. **Todo mundo novo nasce com os dois** (#1383): a carga do cenário (`ScenarioWorldRules`) completa o que o arquivo não traz com
`PlayerRules.ForNewWorld`, o único lugar do padrão. O que o cenário ou o pacote declara fica; `"Impact": null` ou `"Fast": null` desliga. **Mundo salvo não ganha a
regra**: ela mora no save, e ninguém passa a ter fome, freada e tombo no meio da partida. Código: `Players/Impacts.cs`,
`Extraordinary/Realtime/PowerMobility.Thrown.cs` e `Players/HighSpeed.cs`.

## `Players.Impact` (#1191): o que empurra um corpo

Tudo entra por uma conta só, `Impacts.Push`: um impulso (kg·m/s) num rumo. Dividido pela massa dá a velocidade; dividida pela firmeza (músculo, força do
poder, defesa, gravidez, corrida) dá a resposta: balança, dá passos, cai ou é lançado.

| Vem de | Como vira impulso |
|---|---|
| soco (na briga e na agressão em casa, #1387) e projétil | `MomentumPerHarm` × o dano que passou; a briga de mãos leva alguém a no máximo `BlowMps`, vezes a força do poder |
| explosão | `BlastMomentumPerHarm` × o dano; cai com a distância até `BlastReach` raios; parede no meio protege |
| corpo lançado ou correndo | massa × velocidade, repartidas com quem é atingido |
| vendaval | a força do vento no corpo por `GustSeconds` |
| desabamento | `RubbleKg` caindo de um andar |

O carro que atropela usa `Impacts.Rammed`, mas nenhum veículo do motor anda hoje depressa o bastante para isso.

- **Trajeto**: arco, telhado, parede, água, gente e deslize, calculados uma vez, com o instante de cada trecho. Quem lê a posição pergunta a `Impacts.Moving`.
- **Choque**: acima de `SafeMps` fere pela energia; a resistência a `impacto` protege; o prédio atingido também sofre. Acima de `FaintMps` pode desmaiar, e
  quem está perto acode.
- **Quem é lançado larga o que fazia.** Quem está preso leva junto o peso de quem o segura; no colo, quem o leva é que sente; a gestante firma menos.
- **Fica à espera**: `CombatState.Thrown` até levantar. O jogador ouve «espere levantar».
- **Na tela**: `thrown` do observável, com `how`, `cause`, instantes e `legs`. O cliente solta o corpo em volta desse trajeto (`Scenes/loose/`).

- **Gente comum** (#1383): o golpe comum derruba às vezes, conforme a força de quem bate e o peso, o músculo, a idade (`ElderFooting`), a gravidez, a saúde e a
  corrida de quem apanha, e só a força de um poder tira alguém do chão. O vento só atinge quem o vendaval já feriu, derruba perto da força 10 e só faz voar quando
  empurra mais que o peso do corpo. A queda diz a causa em `BodyThrown`. O motor não tem embriaguez, então ela ainda não pesa.

## `Players.Fast` (#1163): quem corre acima de uma pessoa

Precisa de `Impact`. Vale acima de `RunMaxMps`, para jogador e NPC.

| Campo | Efeito |
|---|---|
| `BlurMps` | a partir daqui o olho comum só vê um rastro: não reconhece, não testemunha o autor. Quem reage N vezes mais rápido vê até N vezes isto |
| `BrakeG` | soltou a corrida, desliza até parar |
| `HungerShare` | a fome pela distância e pela velocidade |
| `WeakHunger` | abaixo desta fome a corrida por poder perde velocidade, até a de qualquer pessoa; o mundo volta a andar junto |
| `FaintHunger` | quem insiste em correr com a fome até aqui desmaia |
| `QuickHands` | golpe, guarda e revide se recuperam na proporção da corrida por poder (com fome, menos) |

Os quatro últimos são de #1361, como o teto e os pontos fracos em [speed-limits.md](speed-limits.md). O padrão de um mundo novo é `FastBodyRules.NewWorld`;
`doze-vidas` e `filho-do-poente` trazem os seus números.

De frente contra a parede, o corpo bate com o que não conseguiu frear (a reação divide a velocidade); de lado, raspa e segue. Quem está no caminho é
atropelado, e os dois se ferem. O atrito com a parede come a subida: ninguém escorrega parede acima.

**Carro parado** (`ParkedCars`, #1361): sólido até 1,4 m para quem anda, corre ou é lançado, na vaga ou onde o largaram; a máscara de passos do cliente diz o mesmo.
Quem já está na área dele sai, a soleira nunca é tapada, carro que fecharia uma porta ou um pedaço de rua (na vaga ou largado) não barra e quem está num carro passa.
Ir a um lugar tapado por carro, ou a quem está nele, acaba na célula livre mais perto dele; sem rota nenhuma a ida acaba onde a pessoa está, sem salto. A rota de rua dos NPCs ainda não o conhece (#1417).

## `time.scale:<m/s>:<% do mundo>`: o relógio de quem corre

Um token por degrau no poder; entre dois degraus a passagem é contínua, e quem corre nunca se vê mais devagar por ir mais depressa
([speed-limits](speed-limits.md)). Quem joga sozinho e corre a essa velocidade vê o mundo inteiro andar devagar; o mundo que sai é o mesmo
([ADR-0089](../adr/ADR-0089-tempo-de-quem-corre.md)). O cliente recebe a escala em `worldScale` da pose e do status.

### Na tela (`Scenes/speed/`, #1164, #1361)

`movement.trail:<id>` no poder aponta uma aparência em `Presentation.runs`, conferida na carga; sem ela, só o ar deslocado. O observável leva `blur` e `run`.

| Campo de `runs` | O que muda |
|---|---|
| `form` | `arc` (quebrado, de descarga), `veil` (véu que ondula) ou `shard` (cacos que caem) |
| `colors` | até 3: o corpo do rastro, a borda, o miolo |
| `width`, `jag`, `bands`, `lastsS` | largura (u), quebra, quantas fitas e quanto tempo ficam no ar |
| `discharge`, `light`, `intensity` | descargas, luz no chão e nas paredes, força geral |
| `steps` | as 4 velocidades (m/s) em que a corrida muda: vento, imagens, descarga, estouro |

- **Quem vê**: um borrão com a silhueta e as cores da própria pessoa, imagens que ficam para trás, fitas, luz e poeira; no máximo 6 corredores desenhados.
- **Quem corre**: a chuva, a água e o gesto dos outros na escala do motor; túnel nas gotas, linhas, som abafado, câmera; na freada, o corpo se joga para trás e
  risca o chão. Com fome, o rastro falha, a respiração pesa e um aviso diz para comer.
- `speed_trail.gd` desenha os dois casos; `speed_body.gd` tira a silhueta (corpo de peças ou de pele e osso). Nasce ao correr muito e se desfaz ao parar.
- Fotos e vídeo: `Scenes/dev/speed_shots.gd`. Para jogar: Novo mundo → Modo carreira → "Elias, o rapaz de outro planeta"; ele já corre.

## `Players.Dead` (#1188): o corpo de quem morreu

Vale em todo cenário, no passo fino (com alguém olhando). Ausente, os números abaixo.

| Campo | Efeito |
|---|---|
| `Hours` (24) | o prazo: ninguém o levou, o corpo sai; 0 = some na hora |
| `TakeAfterMinutes` (60) | o velório: antes disso ninguém se dispõe a levá-lo |

- **Onde**: no ponto em que o motor tinha a pessoa ao morrer (`WorldState.LyingDead`), virada pelo golpe ou pelo voo. Dentro de casa, no andar e na célula.
- **Quem leva**: um adulto livre a até 40 m, da família primeiro. Ele anda até o corpo (`BodyTaken` no registro); sem ninguém, tenta de novo a cada meia hora.
- **Custo**: só eventos agendados; nada por NPC nem por tick. Quem volta à vida deixa de ser corpo.
- **Na tela**: `lying` do escopo. Quem morre à vista cai da pose em que estava e descansa; assentado, sai do quadro (`Scenes/render/lying_people.gd`).
