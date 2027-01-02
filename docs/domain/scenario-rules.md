# Regras do cenário

O que um cenário JSON pode dizer sobre as regras do mundo, e o que cada cenário do repositório diz hoje (#162).

## O bloco `Rules`

Opcional, na raiz do cenário ou em `blocks` de um [pacote](packs.md). A chave é a regra do mundo sem o sufixo (`FamilyRules` → `Family`), e o
que está dentro usa os nomes dos campos do motor. Sem o bloco, o mundo é o mesmo de antes, bit a bit.

```json
"Rules": {
  "_porque": "chave com _ é comentário",
  "Disease": { "Preset": "PreIndustrial" },
  "Population": { "LifeTable": { "Preset": "PreIndustrial" } },
  "Economy": { "SurplusDrawShare": 1, "Credit": { "Preset": "Default", "WorkingTermMonths": 24 } },
  "Family": { "Unions": { "Preset": "Modern" } }
}
```

- **Junta campo a campo** sobre a regra que já valia (a do bloco próprio do cenário, ou o padrão). Objeto dentro de objeto também; dicionário,
  chave a chave (`null` tira a chave); lista entra inteira.
- **`Preset`** começa de um conjunto pronto do motor: o nome do membro estático do tipo (`Default`, `Modern`…), em qualquer nível. Os outros
  campos do mesmo objeto valem por cima dele.
- **Campo errado é recusado** com o caminho (`Rules.Economy.Credit.Juro: campo desconhecido`), e a regra pronta passa pelo mesmo validador
  da regra escrita em código.
- **Bloco próprio desligado** (`"Brain": { "Enabled": false }`) não se liga por aqui: é erro, para os dois não discordarem calados.
- **O que cruza é conferido de novo**: a lenha, a fibra, a candeia, a carne e o lenheiro não podem usar o número de outra coisa do cenário, venha ele do
  bloco próprio ou de `Rules` (`Hearth`, `Wildlife`). O celeiro mora em `Rules.Agriculture.Granary`.
- Regra nova do mundo (propriedade de `WorldState` que termina em `Rules`) já nasce com leitor. `ScenarioRulesTests` reprova se faltar a prova
  de que o JSON e o código dão o mesmo mundo.

Habilidades (`SkillsRules`) não são regra do mundo: os sistemas as recebem do código, iguais para todos.

## Levantamento

`=`: igual à vila de código. **próprio**: outro valor. **desligado**: a regra existe e o cenário não a usa. `OrphanGoodsTests` e
`ScenarioSurveyTests` conferem esta página com os mundos carregados.

| Regra | Bloco próprio | Sem bloco | default | test-civilization | test-living-village | test-scifi | sandbox-casal | vila-pequena | cidade-media | grande-metropole |
|---|---|---|---|---|---|---|---|---|---|---|
| `Agriculture` | `CropYear`, `Granary` | ano de safra | próprio | próprio | próprio | próprio | desligado | = | = | = |
| `AnimalSpecies` | `Wildlife.Life` | lobo e presa | próprio | próprio | próprio | próprio | próprio | = | = | = |
| `Appearance` | `Appearance` | sem herança de aparência | = | próprio | = | = | próprio | próprio | próprio | próprio |
| `BiomeSeasonTemperature` | — | tabela da vila | = | = | = | = | = | = | = | = |
| `Body` | — | corpo da vila | = | = | = | = | = | = | = | = |
| `Brain` | `Brain` | ligado | = | = | = | = | = | = | = | = |
| `City` | `Dynamics`, `CityLayout` | sem expansão | próprio | próprio | próprio | próprio | próprio | próprio | próprio | próprio |
| `Climate` | `Climate` | desligado | desligado | próprio | desligado | desligado | próprio | próprio | próprio | próprio |
| `Combat` | — | da vila | = | = | = | = | = | = | = | = |
| `Cosmos` | `Cosmos` | sem céu próprio | = | = | = | = | = | próprio | próprio | próprio |
| `Crime` | `Crime` | ligado | = | = | = | = | próprio | próprio | próprio | próprio |
| `Culture` | `CultureValues` | sem cultura como estado | = | = | = | = | próprio | próprio | próprio | próprio |
| `Dearth` | `Dearth` | sem cozinha do celeiro | = | desligado | desligado | desligado | = | = | = | = |
| `Disease` | `Disease` | desligada | desligado | próprio | desligado | próprio | desligado | desligado | desligado | desligado |
| `Economy` | campos de raiz | sem crédito, oficina nova nem ferramenta | próprio | próprio | próprio | próprio | próprio | próprio | próprio | próprio |
| `Emergency` | `Emergencies` | ninguém assalta, sobe ao telhado nem voa | = | = | = | = | próprio | próprio | próprio | próprio |
| `EmergentName` | `EmergentNames` | ninguém dá nome | = | = | = | = | = | = | = | = |
| `EmergentTrade` | `EmergentTrades` | nenhum ofício nasce | = | = | = | = | = | = | = | = |
| `Family` | `Naming`, `Marriage`, `Kin`, `SmallChild`, `Engagement`, `HouseholdCare`, `Family`, `Unions` | da vila | = | próprio | próprio | próprio | próprio | próprio | próprio | próprio |
| `Fire` | `Fire` | nada queima | = | = | = | = | próprio | próprio | próprio | próprio |
| `Hearth` | `Hearth` | sem lenha, roupa de inverno nem candeia | desligado | desligado | desligado | desligado | desligado | próprio | próprio | próprio |
| `History` | — | poda em 0,4 | próprio | próprio | próprio | próprio | próprio | próprio | próprio | próprio |
| `Invention` | `Invention` | ligada | próprio | = | = | = | = | = | = | = |
| `LifeStage` | — | 14 e 64 anos | = | = | = | = | = | = | = | = |
| `Lineage` | `Lineages` | sem linhagens | = | = | = | = | = | = | = | = |
| `NaturalWater` | `NaturalWater` | ligada | = | = | = | = | = | = | = | = |
| `Needs` | `Needs`, campos de raiz | da vila | = | = | = | próprio | próprio | próprio | próprio | próprio |
| `Novelty` | `Novelty` | todo design é novo | = | = | = | = | = | = | = | = |
| `Ontogeny` | `Ontogeny` | humana | = | = | = | = | = | = | = | = |
| `Organization` | `Organizations` | sem guildas | = | = | = | = | = | = | = | = |
| `Paving` | `Paving` | desligada | próprio | próprio | = | = | próprio | próprio | próprio | próprio |
| `Perf` | — | tetos da vila | = | = | = | = | = | = | = | = |
| `Period` | `Dynamics` | sem mudança de ofício | = | = | = | = | = | = | = | = |
| `PlantSpecies` | — | da vila | = | = | = | = | = | = | = | = |
| `Player` | `Players` | corpo e corrida de mundo novo (#1383) | próprio | próprio | próprio | próprio | próprio | próprio | próprio | próprio |
| `Population` | `LifeTableBrackets` | a tabela é obrigatória | próprio | próprio | próprio | próprio | próprio | próprio | próprio | próprio |
| `Presence` | `Presence` | desligada | = | desligado | desligado | desligado | = | = | = | = |
| `Press` | `Press` | sem jornal (#1566) | = | = | = | = | = | = | = | = |
| `Rail` | `Railways` | nenhum trem corre | = | = | = | = | = | = | = | = |
| `Theft` | `Theft` | ligado | = | próprio | = | = | = | = | = | = |
| `Transit` | `Transit` | sem ônibus | = | = | = | = | próprio | = | = | = |
| `Wildlife` | `Wildlife` | fauna sem porte, idade nem caça | desligado | desligado | desligado | desligado | desligado | = | = | = |

O que salta aos olhos: **a doença só existe na vila de código e nos cenários de teste**. Os mundos do menu têm o clima do
planeta deles e a economia da vila, mas ninguém adoece neles. A lenha, a caça e o celeiro que decide também não estão nos cenários de teste, que são
o mundo sem elas; as três vilas do menu na tabela e a vila de código têm as três.

## Bens sem uso

Nenhum cenário produz bem que ninguém gasta (boca, receita, ferramenta, obra, oficina nova ou móvel); `OrphanGoodsTests` reprova com o nome do
bem. O ferro do `test-living-village` era o único órfão: agora é a ferramenta do lavrador.

## Época pronta

O pacote [`epoca-pre-industrial`](../../scenarios/packs/epoca-pre-industrial/pack.json) liga num mundo novo a tábua de vida, a doença e o
crédito da vila de código. O clima fica o do lugar. É escolha de quem cria o mundo; nenhum cenário o usa sozinho.

Medir um cenário, com ou sem pacotes, em várias seeds:
`dotnet run -c Release --project src/LivingWorld.Workers -- demography-report 1 20 100 10 scenarios/default.json scenarios/packs/epoca-pre-industrial/pack.json`
