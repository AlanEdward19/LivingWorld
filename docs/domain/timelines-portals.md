# O portal que se atravessa

> Issue #1453 · parte de [timelines-passages.md](timelines-passages.md). Só na passagem que declara `Portal`; nas outras, quem abre vai no fim de `Open`.

Usar o poder não leva ninguém: abre um **portal**, uma coisa do mundo, com lugar, destino, dono e prazo. Só viaja quem o atravessa com o corpo.

## O dado

`"Portal": { "StaysMs": 30000, "MasteryMs": 30000, "AfterMs": 8000 }`

| Campo | O que é |
|---|---|
| `StaysMs` | por quanto tempo espera alguém entrar |
| `MasteryMs` | quanto a mais com o domínio inteiro do poder de quem o abriu |
| `AfterMs` | quanto ainda fica aberto, dos dois lados, depois de uma passagem |

## Como é

1. No fim de `Open` a história cede ou não, como sempre. Cedeu: o portal se abre na célula livre mais à mão, até três passos à frente de quem o abriu, no
   mesmo prédio e andar, a que se chega andando. O corpo dele fica livre.
2. O que se pagou está pago. Se ninguém passa, o portal se fecha no prazo e nada volta. Um portal por pessoa: com um à espera, não abre outro.
3. Entra quem pisa a célula dele, seja quem for. Daí em diante é a etapa `Pass`, com tudo o que ela já tem (luz, quem segura, quem vai junto).
4. Do outro lado ele chega num ponto livre, nunca sobre alguém, e o portal está ao pé dele, pelo que resta de `AfterMs`. Enquanto está aberto, por
   ele se volta à linha de onde se saiu. Depois some dos dois lados.
5. Se a linha aonde ele levava deixa de existir, fecha-se, e quem não o usou recebe o que pagou.

O portal vai no save (`MultiverseState.Portals`, campo opcional: save antigo abre) e na cópia de uma linha: quem volta a um instante em que um portal
seu estava aberto encontra-o aberto. Os fatos `PortalOpened` e `PortalClosed` ficam na história.

## Sem poder e sem objeto (#1463)

Sempre há como voltar para casa. O lugar onde alguém chegou guarda a marca dele: passados `WayHome.AfterDays` dias, se ele a pisa e não tem mais com que
voltar, ela se abre por `StaysMs` para a casa dele, sem custo e sem risco. É um portal como os outros, e pode abrir-se de novo. O diário diz onde ela está.

## Para a tela

`GET /multiverse/crossing` traz em `portals` os que ele vê e o que abriu: célula, andar, quando fecha, se é dele, se já foi usado. A prévia traz
`passage.portalMs`, para dizer antes de pagar quanto tempo ele terá.

Em `self` vem o outro eu, enquanto ele o vê e já o reconheceu; em `guardian`, quem zela pela história e as respostas que valem agora.

## Os outros

Com o portal aberto e o mundo no passo fino, o motor olha em volta dele duas vezes por segundo (`PortalCrowd`); sem portal, nada roda.
- Quem pisa a célula passa: morador, criança, quem fugia. Leva quem tem nos braços.
- Quem o vê decide uma vez, pelo que é: abertura, coragem (a criança teme menos), o medo do momento, a falta de quem já passou e o perigo de onde está.
- Quem o abriu e ainda não passou vai até ele, mesmo sem ninguém a conduzi-lo.
- Quem passa sai daqui e existe lá, como qualquer viajante; a falta dele é sentida pelo que já a sente (casa, trabalho, busca).

**O portal do passado.** Uma linha aberta num instante em que o portal estava aberto guarda o portal, com o destino que ele tinha. Quem passa por ele ali, até o
eu do passado, abre ou alcança uma linha como da primeira vez. A linha de onde quem joga saiu não muda. No limite de universos a passagem é recusada, sem
travar: ninguém some.

## O encontro consigo (`Multiverse.Meeting`)

Quem chega a um tempo em que já vive alguém que é ele começa a ser conferido (`SelfMeetings`): de segundo em segundo perto, de longe em longe longe.

| Campo | O que é |
|---|---|
| `FaceM` | até quantos metros se reconhece o próprio rosto |
| `LikeYears` | com quantos anos de diferença já não se parecem; até lá, cada ano encurta a distância |
| `Shock` | o tamanho do susto |
| `Paradox` | quanto o encontro gasta da história |

- **Reconhecer** pede ver o rosto: sem parede, perto, com idade parecida e sem um poder que lhe mude a forma.
- **O susto** é maior em quem não esperava e em quem é nervoso: medo, sono perdido, uma lembrança que fica. Ele foge, chega perto ou para, pelo que é.
- **Quem vê os dois** estranha pela cultura que tem, lembra e conta; a hostilidade vira má fama, que a justiça lê.
- **O encontro tem degraus**: viu, perto, falou, tocou, feriu. Cada um entra uma vez na história (`SelfMet`), deixa rastro (#1173), e o guardião (#1174) o lê.
- **O desgaste** cresce com o degrau e com o tempo juntos, e entra na conta da colisão entre universos (#691) pelas causas que já existem.

## O que ainda não faz

Bichos, carros e objetos não atravessam. O eu do passado vive pela rotina dele: as ordens que quem joga deu naqueles dias não se repetem. A chegada antiga de
um viajante também não se repete numa linha nova: vê-se o portal, não o corpo que saiu dele.
