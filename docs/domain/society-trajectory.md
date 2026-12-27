# Trajetória da sociedade (issue #125)

A história de uma cidade em marcos: como surgiu, o que a mudou, por que, e o que ficou dela. Tudo aqui é **leitura**: não
sorteia, não emite evento e não muda o hash. Código em `src/LivingWorld.Simulation/History/Trajectory/`.

## Três consultas que nunca se misturam

| Consulta | Quem pode ler | O que diz |
|---|---|---|
| `SocietyTrajectoryQuery` | motor (`EngineScope`) | o que aconteceu, com causas e indicadores |
| `SocietyLegacyQuery` | motor (`EngineScope`) | o que sobrou de uma cidade extinta |
| `SocietyTaleQuery` | jogo | o que os moradores contam, com a data e o tamanho que eles dão |

Fato que ninguém da cidade conta não aparece na terceira, mesmo que tenha acontecido ali e outra cidade o conte.

## Marcos

| Marco | Evento | Forma |
|---|---|---|
| `founded`, `daughter_founded` | `SettlementFounded` ou, sem ele, a data e a mãe que a cidade guarda | único, na filha e na mãe |
| `merged_into`, `absorbed` | `CityMerged` | único, na filha e na mãe |
| `famine`, `thirst` | `Starvation`, `Dehydration` | episódio |
| `emigration`, `arrival` | `Emigrated` | episódio, por cidade de destino ou de origem |
| `outbreak_started`, `outbreak_ended` | `OutbreakStarted`, `OutbreakEnded` | único |
| `technology_discovered`, `technology_adopted` | os do mesmo nome | único |
| `sky_impact`, `grid_failure`, `world_ended` | `AsteroidImpact`, `GridFailure`, `WorldEnded` | único, em toda cidade de pé naquele dia |

Nem todo sistema que funda cidade grava o evento. A fundação lida da cidade vem sem `EventId`, sem causas e com `ChainComplete` falso. A vila
que já existia quando o mundo começou não foi fundada por ninguém e não tem o marco.

**Episódio**: enquanto houver um evento por ano, sem pular ano, é o mesmo marco, com a contagem e o primeiro e o último tick.

Um sistema novo que transforma cidades acrescenta **uma linha** em `SocietyMilestones`: a consulta não muda.

## Causas

Cada marco traz a cadeia de `CauseEventId`, da causa mais próxima até a raiz, e os sistemas por onde ela passou. Num episódio, quem
explica é o primeiro evento com causa registrada. `ChainComplete` falso quer dizer que falta um elo no log. A cadeia só mostra o que o
emissor registrou: as causas que ainda faltam são da #113.

## Indicadores antes e depois

São as amostras anuais do [observatório](civilization-observatory.md) que cercam o marco: a última antes do primeiro evento e a
primeira depois do último. Quem chama entrega a série; sem ela, os dois lados são nulos.

## Legado

Cidade que foi absorvida ou ficou sem ninguém: a herdeira, as cidades-filhas (e onde cada uma continua), as técnicas que ela usou e
quem ainda as usa (com a marca das que passaram na fusão) e quantos descendentes do fundador vivem. A linhagem sai dos nascimentos
guardados na história, porque os mortos antigos já foram arquivados. Cria de bicho grava o mesmo tipo de evento e fica de fora.

## Onde fica a cidade no evento

`Emigrated`, `Starvation` e `Dehydration` gravam a cidade no fim do payload. Em log de antes disso, usa-se a cidade em que a pessoa
consta; para quem mudou de cidade, só se sabe a chegada.

## Rota e janela

`GET /cities/{id}/trajectory` responde o que os moradores contam; o relato que resume um ano ruim fala de várias pessoas, sem a contagem. Com `?view=truth` e o cabeçalho `X-Engine-Scope`, responde os marcos
e o legado, em outro formato, e grava na auditoria quem leu. O log é filtrado no banco por tipo de evento (`LoadEventsWithCauses`), com as causas, e somado ao que
ainda não foi gravado. No jogo, o botão "História da cidade" do painel da cidade abre a janela; a escolha "Como aconteceu de verdade" só
aparece com a credencial de motor no ambiente. Os números antes e depois ficam vazios enquanto o servidor não guardar a série.
