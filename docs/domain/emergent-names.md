# Nomes, novidade e linhagens do que emerge

> Issue #61, [ADR-0085](../adr/ADR-0085-nome-novidade-linhagem-ideologia.md), [ADR-0013](../adr/ADR-0013-emergencia-aberta-motor-estrutura-llm-nome.md) e [ADR-0014](../adr/ADR-0014-canonico-vs-volatil.md). Código:
> `src/LivingWorld.Simulation/Naming/`, `Invention/DesignNovelty.cs`, `Population/Lineages/`. Três blocos opcionais do cenário, desligados por padrão;
> sem eles o mundo é byte a byte o de antes. Um pacote ([packs](packs.md)) também os traz.

## Nome (`EmergentNames`)
A coisa ganha nome **na hora em que nasce**, dado pelo povo de quem a fez; cada outro povo dá o seu na hora em que alguém dele a aprende
(`Denominating.AtBirth`). Uma passada mensal só acha quem a conheceu de outro jeito: quem casou ou nasceu numa linhagem, e o mundo salvo antes do bloco.

| Coisa | Id estrutural | Quem dá nome |
|---|---|---|
| Invenção física | `design:{id}` (a variação usa o da invenção) | cultura de quem sabe fazer |
| Técnica composta | `technology:{categoria}:{vetor}` | cultura que a tem |
| Ofício nascido ([emergent-trades](emergent-trades.md)) | `trade:{id}` | cultura de quem o exerce (com ou sem este bloco) |
| Linhagem | `lineage:{id}` | cultura de quem é dela |
| Remédio e outro preparado | `remedy:{id}` | cultura de quem sabe preparar |
| Povo separado ([culture](culture.md)) | `culture:{id}` | ele mesmo |
| Ideologia ([ideology](ideology.md)) | `ideology:{id}` | cultura de cada adepto |
| Organização | `organization:{id}` | cultura dos membros |

A frase que diz o que é a coisa fica em `EmergentNames` (`Uses` e `Techniques`); função sem frase é dita sem inventar para que serve.
Tipo novo de coisa entra com `AtBirth` onde ele nasce e uma linha em `EmergentNamingSystem.Sources`. O **fato** (cultura, coisa, token, quando, quem) é canônico
(`Denominations`). O **texto** não: é uma palavra feita das sílabas da cultura e do token, sempre a mesma; a LLM pode propor outra, que só troca o
rótulo ([regras de aceite](emergent-trades.md#nome)). Nada nasce por ter nome, e nada espera nome para existir.

**O que muda no mundo**: ensinar uma invenção perde menos quando o povo de quem aprende já tem palavra para ela.

| Campo | Padrão | Perda da fidelidade ao aprender |
|---|---|---|
| `NoWordLossPm` | 200 | o povo não tem palavra para a coisa |
| `OtherWordLossPm` | 60 | tem, mas é outra |

Mesma palavra, ou quem já sabe uma variação: sem perda. A primeira pessoa de um povo a aprender paga a perda maior e já lhe dá nome para os próximos.

## Novidade (`Novelty`)
Um design que nasce é comparado com as invenções vivas da **mesma função**. Abaixo do limiar é variação da mais parecida: guarda de qual é, usa o nome
dela e quem sabe uma aprende a outra sem estranhar. A comparação é com a invenção mais antiga viva da linhagem, para pequenos passos não levarem o nome longe.

| `Measure` | Limiar | O que mede |
|---|---|---|
| `Distance` (padrão) | `MinDistancePm` 300 | diferença média das partes, em tipo e medida (0 a 1000) |
| `Parts` | `MinParts` 2 | quantas partes um tem e o outro não |

As técnicas de mobilidade já têm o limiar delas (`EmergenceRules.NoveltyThreshold`).

## Linhagens (`Lineages`)
Cada pessoa tem 32 genes: 16 que não fazem nada e só derivam, 16 de frio ou de calor. O fundador os tem sorteados da semente; quem nasce recebe um
alelo de cada pai, com mutação rara. Quem tem os genes do clima onde mora tem mais filhos (`ClimateLossPm`).

Uma vez por ano: a cidade que passou `IsolationYears` recebendo menos de `MaxInflowPm` de gente de fora, e cujos genes distam `MinDistancePm` dos do
resto, vira uma linhagem própria (evento `LineageSplit`). Não há raça declarada: é só genética, lugar e tempo. Um casal de linhagens diferentes tem
`CrossFertilityPm` da fecundidade normal (**0 = não têm filhos**; 500 é o padrão). O filho dos dois é da linhagem com que os genes dele mais parecem.

| Campo | Padrão | | Campo | Padrão |
|---|---|---|---|---|
| `MinDistancePm` | 300 | | `ClimateLossPm` | 300 |
| `IsolationYears` | 60 | | `ColdC` / `HotC` | 0 / 30 °C |
| `MaxInflowPm` | 5 | | `MutationPerMillion` | 500 |
| `MinMembers` | 20 | | `CrossFertilityPm` | 500 |

**É lento de propósito.** Em aldeias de ~150 pessoas, 600 anos sem contato dão distância de 140 a 230; com dois jovens de cada lado trocando de
aldeia por ano, 36 a 63. Em 100 anos com o padrão ninguém se separa; um mundo que queira ver isso baixa o limiar.
Quem atravessa para outro universo leva os genes escritos no corpo. A linhagem é registro do livro de cada universo: onde ela não existe, a pessoa conta
como a de todos (0), e volta a ser da sua ao voltar para casa.
Quem ainda está só na população agregada de uma cidade não entra na conta; ao ganhar vida própria, tem genes de fundador.

## Leitura e medida
- `GET /names`: o que tem nome, em que cultura, o texto e de onde veio. `GET /designs/{id}`: `name` e `variationOf`; a ficha da peça mostra o nome.
- `dotnet LivingWorld.Workers.dll names-probe <seed> <anos> [on|off|unnamed|labels|creedless]`: o mesmo mundo com e sem emergência, sem nomes, com rótulos escritos ou sem ideologias.

Ver também: [invention](invention.md) · [names](names.md) · [genetics-and-family](genetics-and-family.md) · [fase 24](../roadmap/phase-24-emergence.md)
