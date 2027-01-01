# Pacotes de dado

Um pacote soma conteúdo a um mundo na hora de criá-lo, só com dado. Decisão e alternativas: [ADR-0070](../adr/ADR-0070-pacotes-de-dado.md).

## O arquivo

`scenarios/packs/<id>/pack.json` (vem no jogo) ou `<pasta dos mundos>/packs/<pasta>/pack.json` (do jogador; `PacksDirectory` troca). Exemplo pronto:
[vigia-do-farol](../../scenarios/packs/vigia-do-farol/pack.json).

| Campo | Regra |
|---|---|
| `format` | `1`; outro número é recusado |
| `id` | minúsculas, números e hífen |
| `version` | inteiro a partir de 1; é rótulo, guardado no mundo |
| `name`, `description`, `menu` | o que a tela mostra (o nome, numa linha só); `"menu": "era"` faz dele uma escolha de Época no Mundo livre (#1435) |
| `requires` | ids que têm de vir antes no pedido |
| `replaces` | o que o pacote troca de propósito: `Lista/id` (`Objects/table`) ou `Bloco.campo` (`Climate.MeanMilli`) |
| `blocks` | os blocos, com os mesmos nomes e campos do cenário |

Campo desconhecido, texto fora do limite ou tipo errado recusa o arquivo. Limites: 1 MiB, 2000 itens, 16 pacotes por mundo, 100 subpastas na pasta do
jogador. Link (pasta ou arquivo) é recusado: nada fora da pasta é lido. Um pacote ruim aparece na lista com o erro e não atrapalha os outros; o
que repete o `id` de um do jogo também (`pasta:<nome>` na resposta), e o do jogo continua valendo: para mexer numa cópia, troque o `id` dela.

## Como se junta

- **Item novo** entra na lista. **Id que já existe** é recusado; com `replaces`, o item inteiro é trocado (não campo a campo).
- **Valor que o cenário já tem** só muda com `replaces`. Valor que ele não declara (o padrão do motor) pode ser escrito direto.
- **Fome, sede, sono e social** trocam-se pelo campo de raiz (`HungerDecayPerHour`...) com `replaces`, mesmo se o cenário os declara no bloco `Needs` (#258).
- **Móveis** (`Furnishings`), **turnos** e **respostas culturais** só se acrescentam. **Recurso** repetido é sempre recusado.
- A ordem é a do pedido. O resultado passa pelo validador de cenário de sempre; o primeiro erro recusa tudo e nada é criado:
  `pacote 'x': blocks.Objects[0].id: 'table' já existe; declare "Objects/table" em replaces para trocar`.

**Nome de campo errado não passa calado.** O servidor troca o valor de cada campo do pacote e vê se algo do que o motor lê muda; se nada muda, o
campo não existe para ele: `blocks.Climate.Weather.Planet.DayHour: campo desconhecido (o motor não lê)`. Não há lista de campos a manter, então um
campo novo do cenário já vale em pacotes. Campo que o cenário já escreve no mesmo lugar é conhecido e não gasta tentativa. `_nome` é comentário.
A conta tem teto **por pedido**, somando todos os pacotes, e quem passa é recusado com o motivo: 2000 campos por pacote, 16 sem efeito, e
validações × tamanho do cenário já somado até 32 Mi. O mapa (`Cells`) só conta para os blocos que o leem. A resposta fica guardada, e a conta para se o jogador sai da tela.
Nome de campo tem até 100 letras; `requires`, até 15 ids; `replaces`, até 2000 textos de 200 letras, 64 mil somadas. A recusa é uma linha de até 300.

**Número absurdo é recusado no cenário**, com ou sem pacote (ruas e lotes de `CityLayout`, entrega de casa, encomendas de oficina, ofício repetido
em `Dynamics`). Um teste põe os piores valores em cada campo numérico: ou é recusado, ou o mundo abre e anda. O que ainda assim falhar ao montar o
mundo vira recusa com o nome do pacote, nunca erro 500.

O que **não** é de pacote: semente, tamanho do mapa, lugares e pessoas (são de quem cria o mundo), limites de desempenho e o encanamento do
arquivo. A lista, com o motivo de cada um, é `ScenarioPackBlocks.NotForPacks`; um teste confere que toda chave dos cenários do repositório está
de um lado ou do outro. O criador de poderes também se estende por pacote (`PowerMaker`, em [creator-content.md](creator-content.md)). Somar `Objects` a um cenário sem catálogo liga o modo de objetos naquele mundo, como faria escrito no cenário.

## Somar um bloco

Uma classe `IPackBlock` com construtor vazio em qualquer pasta de `LivingWorld.Simulation`:

- `Id`: o nome na raiz do cenário. `Shape`: como as listas se juntam (o padrão serve para listas com `id`).
- `Validate(cenário)`: o validador do próprio loader, com o erro começando pelo caminho do campo.
- `Read(cenário)`: o que o loader leu, para a conferência de campo desconhecido.
- `ReadsMap`: verdadeiro só se o loader olha `Cells`; os outros blocos recebem o cenário sem elas.

O registro a acha sozinho. O bloco também tem de ser lido pelo `ScenarioLoaderV2`: nada existe só em pacote. Modelo: `Packs/Presentation/`.

## O bloco `Cosmos`

O mesmo do cenário ([cosmos.md](cosmos.md)), com o validador dele: `Systems`, `Home.Bodies`, `Home.Belts` e os eventos declarados somam por `Id`.
O alvo de um fim de mundo e o porto de uma viagem são conferidos com o universo já somado. Use a grafia do cenário (`Systems`, não `systems`).

## O bloco `Presentation`

Como poderes e formas aparecem. O motor só guarda e valida; quem desenha é o cliente (`GET /extraordinary/presentation`).

- **`effects[]`**: `id`, `kind` (`aura beam projectile burst trail tether transform shield eyes ground sky portal breath`), `colors` (1 a 3, `rrggbb`),
  `width` 0,02–12, `scale` 0,1–12, `intensity` 0–4, `noise` 0–1, `light` 0–8, `durationMs`; opcionais `sound` (`wave`, `baseHz` 20–4000, `sweep` ±4,
  `noise`, `gain` 0–1,5: som por síntese) e `camera` (`shake` 0–1, `fov` ±30, `hitStopMs` 0–200).
- **`forms[]`**: `id`, `name`, `scale` 0,2–4, `tint`, `hair`, `eyes`, `glow`, `outfit`, `auraId` (um efeito que existe) e até 12 `parts`: `shape`
  (`box cylinder sphere capsule cone blade ring cape`), `anchor` (`head torso back waist handL handR footL footR`), `size`, `at`, `rot`, `color`,
  `glow`, `mirror`.

## Um período que já vem com pacotes

`"Packs": ["<id>", ...]` na raiz do período (até 16, sem repetir). Eles se somam na ordem da lista, então o exigido vem antes. Período sem o campo é o de sempre.

- **Período novo é só um arquivo** em `scenarios/periods/`: entra no menu se declara `Presentation.Name` (sem nome, é exemplo). O que não vale fica de fora, com o motivo no log.
- **A escolha do jogador manda**: com `packIds` no pedido, mesmo vazio, vale a lista do pedido; sem ele, a do período.
- Pacote que falta ou está quebrado recusa a prévia, a criação e o cadastro, com o nome dele. O mundo criado guarda o resultado já somado.
- O nome que o pacote dá a ofício, habilidade, tipo de local, prédio, recurso ou povo vale nas telas do mundo criado (#732): só o que difere do
  período fica guardado nele, até 60 caracteres e numa linha só. No Mundo livre, `GET /periods/{id}/catalog?packs=a,b` já traz os nomes dos marcados.
- `Presentation.Menu` diz onde o período entra: ausente = Mundo livre; `"career"` = Modo carreira, que cria com os pacotes dele e entra no corpo da
  primeira pessoa; `"hidden"` = em lugar nenhum, mas mundo salvo e roteiro ainda o abrem pelo id.
- O motor não soma pacote: um cenário com `Packs` por somar é recusado, não aberto sem eles. O `pack-hash` pede o arquivo de cada um.

## Rotas e tela

- `GET /packs`: os pacotes do servidor, com blocos, exigências, trocas, `texts` e, no que não serve, `error`. A pasta é relida a cada pedido.
  `texts` no arquivo (`{"en_US": [["Lume", "Glow"]]}`, opcional) é a tradução dos textos do pacote: só tela, fora do mundo e do hash (#1373).
- `GET /periods` → `card.packs`: os pacotes que o período traz (ausente se nenhum); os números do cartão já os contam, só somados (quem confere é a prévia).
- `packIds` em `POST /worlds/create`, `/worlds/create/async` e `/worlds/preview`. A prévia com pacote pede o
  cenário completo e monta o mundo até o fim: recusa o que a criação recusaria.
- `GET /world/info` → `packs`: o que entrou no mundo aberto.
- `GET /authoring/extraordinary/primitives`: os tokens de poder que o motor aceita, para escrever `Extraordinary` sem adivinhar.
- No jogo: Mundo livre, passo Começo, só os pacotes que o jogador instalou; os do jogo vêm no Modo carreira, e os poderes deles se dão a qualquer pessoa.

Conferir um pacote sem abrir o jogo (carrega, roda as horas e imprime o hash; a recusa sai com código 1):
`dotnet run --project src/LivingWorld.Workers -- pack-hash scenarios/default.json 24 scenarios/packs/vigia-do-farol/pack.json`
