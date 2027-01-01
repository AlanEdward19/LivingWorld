# Doença que muda (#166)

A lista de doenças é estado do mundo. O cenário dá as primeiras (`DiseaseRules.Diseases`, ver [disease](disease.md)); as outras
nascem durante a vida dele e ficam no livro `WorldState.Diseases` (`DiseaseLedger`: vivas e extintas, em ordem de id). O livro é
nulo enquanto nenhuma nasceu. A doença nova é um `DiseaseProfile` igual aos outros: contagia, adoece, mata e imuniza pelas mesmas
regras. É um modelo abstrato de jogo: o motor não conhece patógeno nenhum.

Tudo abaixo é dado de cenário, em `DiseaseRules.Evolution` (`DiseaseEvolutionRules`). Sem o bloco, a lista é fixa, nada é sorteado a
mais e o mundo é o de antes, byte a byte (golden `disease-evolution-off`).

## De onde vem

- **Mutação**: cada caso novo tem a chance `MutationPerCase` de já ser de uma filha. Cada parâmetro é o da mãe vezes um fator
  sorteado (`MutationSpread`). Contágio, letalidade e prostração dividem parte do fator (`VirulenceTradeoff`): o que passa mais
  também mata mais.
- **Freio da família** (`FamilyPull`): a cada mudança, parte do que a linhagem já se afastara da raiz se desfaz. A que passa mais
  sempre ganha; sem o freio o contágio subia sem teto e, em cem anos, a vila adoecia seis vezes mais e vivia oito anos menos.
- **Salto de bicho**: um sorteio por dia, pela quantidade de fauna (`SpilloverPerAnimalYear`), escolhe um animal e alguém a até
  `SpilloverRadiusCells` dele. Os parâmetros saem das faixas `Spillover`. O animal fica marcado (`VectorDisease`) e a mesma
  doença pode saltar de novo.
- **À mão**: ver "Soltar uma doença".

Teto de `MaxLivingStrains` linhagens vivas, para limitar o custo.

## Quem fica e quem some

- **Lugar da família**: o que os doentes deixam no meio (`Reservoir`) cresce com doentes contagiosos e cai pela meia-vida. Um caso
  do ambiente, ou vindo de fora, é da doença-mãe (peso 1) ou de uma filha (peso do que ela deixou). As filhas **disputam** os casos
  da família; não somam casos novos.
- **Letalidade tem preço**: quem morre para de contagiar e não volta a pegar. A linhagem que mata muito circula por menos tempo.
- **Imunidade entre parentes**: cada filha se afasta da mãe na escala `Antigen` (até `AntigenicStep` por mudança). Ter tido uma
  protege da outra em 1 − distância. Ninguém tem duas da mesma família ao mesmo tempo.
- **Onda**: caso novo depois de `WaveGapDays` sem nenhum. **Endêmica**: circula há `EndemicAfterDays`. **Extinta**: sem doente e
  sem lugar no meio (`ExtinctBelow`). A extinta segue no livro enquanto alguém vivo é imune a ela e a família ainda corre; depois só
  entra na soma `Forgotten` (o nome e as mortes ficam nos fatos), e o livro não cresce com a idade do mundo.

## Nome e história

No terceiro doente com sintoma numa cidade (`RecognizedAtCases`) o povo a reconhece. O nome sai dos sinais, que saem dos parâmetros
(via, duração, prostração), só com palavras do cenário (`SignWords`, `FierceWord`, `SpeciesWords`): "tosse mortal de Vila", "febre de
lobo". A LLM pode renomear, nunca criar. Na história a doença não é gente: o fato fica com a cidade e com quem adoeceu ou decidiu.
Eventos: `DiseaseEmerged`, `DiseaseBecameEndemic`, `DiseaseExtinct`, `DiseaseIntroduced`, `HouseholdQuarantined`.
`DiseaseIntroduced` diz a doença, a cidade e as pessoas. Mundo salvo antes desta regra reabre sem ela, com o mesmo hash.

## O que as pessoas fazem

O medo vem do que se viu **ali** (`Seen`): mortos ÷ doentes com sintoma daquela cidade × `FearPerFatality`, até `MaxFear`. Quem
incuba e quem morreu noutra cidade não contam. Nas doenças do cenário vale `Avoidance`. Quem perdeu um dos seus para ela teme mais
(`WitnessFear` × a lembrança do luto). Só conta com o surto conhecido na cidade (dois doentes).

- **Evitar**: os encontros fora de casa caem com o medo.
- **Fechar a casa**: com medo ≥ `QuarantineFear` e doente de cama, quem manda na casa decide pelo medo, menos a fome da casa, e pela
  aversão a risco. Ninguém dela trabalha fora nem conversa; buscar comida continua. O ar da parede-meia ainda passa. Quem cair de
  cama depois entra na mesma quarentena. Ordem de autoridade é da #117.
- **Abrir**: quando todos os de cama saram ou morrem, no prazo (`QuarantineMaxDays`, 40 dias) ou quando a fome alcança o medo (pior
  desnutrição × `QuarantineHungerWeight`). Na casa de personagem criado ou conduzido por jogador, o motor não fecha.
- **Fugir**: quem já podia emigrar parte mesmo havendo vaga, com chance × (1 + `FlightPerFear` × medo). Com duas cidades ou mais (#764),
  a família parte quando o medo da cidade dela passa de `HouseholdFlightFear` (nulo = não olha), e cada cidade vale a nota ÷ (1 + `FlightPerFear` ×
  medo de lá); a casa fechada espera nela. O doente leva a doença junto.
- **Cuidar**: igual às outras doenças.

## Soltar uma doença

`DiseaseIntroduction`: `DiseaseId` (conhecida) ou `Profile` (nova); alvo `NpcId`, `City` (nome) ou `Region` (`X`, `Y`, `Radius`);
`Cases`; `Day` (só no cenário). O mesmo pedido no mesmo mundo e tick dá os mesmos doentes. Pedido recusado não escreve nada.

- **Console** (token de admin, auditado): `POST /admin/diseases`.
- **"E se"**: `POST /admin/diseases/what-if`, com `days` (1–360, padrão 60). Corre duas cópias do mundo, sem e com a doença, e
  devolve vivos, casos e mortes de cada uma (doença nova: zero caso no mundo sem ela). O mundo não muda.
- **Cenário**: lista `Disease.Introductions`.

## Bloco `Disease` do cenário

`DiseaseScenarioJson` lê e escreve todos os campos de `DiseaseRules`, `DiseaseProfile`, `DiseaseEvolutionRules` e
`DiseaseIntroduction`, com o nome da propriedade. O que falta fica no padrão; campo desconhecido ou fora da faixa falha com o
caminho. O bloco antigo, de cinco campos por doença, carrega igual.

## Medir

`demography-report` imprime uma linha `doencas_do_mundo` por semente. `disease-ledger <seed> <ticks>` imprime o livro.
As taxas são de jogo, **fonte a conferir**.
