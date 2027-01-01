# O portal que se atravessa

> Issue #1453 · parte de [timelines-passages.md](timelines-passages.md). Quem joga sempre abre um portal; a passagem que não declara `Portal` (um mundo salvo antes dele) usa o comum.

Usar o poder não leva ninguém: abre um **portal**, uma coisa do mundo, com lugar, destino, dono e prazo. Só viaja quem o atravessa com o corpo.

## O dado

`"Portal": { "StaysMs": 30000, "MasteryMs": 30000, "AfterMs": 8000 }`

| Campo | O que é |
|---|---|
| `StaysMs` | por quanto tempo espera alguém entrar |
| `MasteryMs` | quanto a mais com o domínio inteiro do poder de quem o abriu |
| `AfterMs` | quanto ainda fica aberto, dos dois lados, depois de uma passagem |

## Como é

1. No fim de `Open` a história cede ou não, como sempre. Cedeu: o portal se abre numa célula livre, até três passos, no mesmo prédio e andar, a que se chega andando:
   à frente de quem olha (`lookX`, `lookY` do pedido); sem lugar ali, ao lado; só então às costas. Fora da tela, uma marca na borda aponta para ele. O corpo dele fica livre.
   Se o tempo corria depressa (velocidade, pulo ou acelerado), volta ao normal quando quem joga começa a passagem, e a tela diz isso (`slowed`): o prazo é
   todo em tempo normal. Se o administrador fixou um passo em que ninguém anda, a passagem é recusada antes do preço. Quem ninguém conduz não abre portal: vai no fim de `Open`.
   Do outro lado o corpo tem outro número e o mesmo rosto: o desenho o tira do número que ele tem em casa (`MultiverseState.FaceOf`).
   Sem célula livre em volta, recusa-se antes do preço; se o cercam enquanto abre, o preço volta (`noRoom`). Partida recusada: o preço volta e o portal se fecha.
2. O que se pagou está pago. Se ninguém passa, o portal se fecha no prazo e nada volta. Um portal por pessoa: com um à espera, não abre outro.
3. Quem o jogador conduz entra ao pisar a célula dele. Daí em diante é a etapa `Pass`, com tudo o que ela já tem (luz, quem segura, quem vai junto).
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

## O que ainda não faz

Por enquanto só quem é conduzido por alguém atravessa. Moradores, crianças, bichos, carros e objetos, e o encontro consigo mesmo, são a segunda parte da #1453.
