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
  sem lugar no meio (`ExtinctBelow`); a doença extinta segue no livro, com casos e mortes.

## Nome e história

No terceiro caso (`RecognizedAtCases`) o povo a reconhece. O nome sai dos sinais, que saem dos parâmetros (via, duração,
prostração), com as palavras de `SignWords`: "tosse brava de Vila", "febre de lobo". A LLM pode renomear, nunca criar.
Eventos: `DiseaseEmerged`, `DiseaseBecameEndemic`, `DiseaseExtinct`, `DiseaseIntroduced`, `HouseholdQuarantined`.
`DiseaseIntroduced` diz a doença, a cidade e as pessoas. Mundo salvo antes desta regra reabre sem ela, com o mesmo hash.

## O que as pessoas fazem

O medo é a parte dos doentes que o povo viu morrer × `FearPerFatality`, até `MaxFear`; nas doenças do cenário vale `Avoidance`.
Só conta com o surto conhecido na cidade (dois doentes).

- **Evitar**: os encontros fora de casa caem com o medo.
- **Fechar a casa**: com medo ≥ `QuarantineFear` e doente de cama, quem manda na casa decide pelo medo e pela aversão a risco.
  Ninguém dela trabalha fora nem conversa até o doente sarar ou morrer; buscar comida continua. Ordem de autoridade é da #117.
- **Fugir**: quem já podia emigrar parte mesmo havendo vaga, com chance × (1 + `FlightPerFear` × medo).
- **Cuidar**: igual às outras doenças.

## Soltar uma doença

`DiseaseIntroduction`: `DiseaseId` (conhecida) ou `Profile` (nova); alvo `NpcId`, `City` (nome) ou `Region` (`X`, `Y`, `Radius`);
`Cases`; `Day` (só no cenário). O mesmo pedido no mesmo mundo e tick dá os mesmos doentes. Pedido recusado não escreve nada.

- **Console** (token de admin, auditado): `POST /admin/diseases`.
- **"E se"**: `POST /admin/diseases/what-if`, com `days` (1–360, padrão 60). Corre duas cópias do mundo, sem e com a doença, e
  devolve vivos, casos e mortes de cada uma. O mundo não muda.
- **Cenário**: lista `Disease.Introductions`.

## Bloco `Disease` do cenário

`DiseaseScenarioJson` lê e escreve todos os campos de `DiseaseRules`, `DiseaseProfile`, `DiseaseEvolutionRules` e
`DiseaseIntroduction`, com o nome da propriedade. O que falta fica no padrão; campo desconhecido ou fora da faixa falha com o
caminho. O bloco antigo, de cinco campos por doença, carrega igual.

## Medir

`demography-report` imprime uma linha `doencas_do_mundo` por semente. `disease-ledger <seed> <ticks>` imprime o livro.
As taxas são de jogo, **fonte a conferir**.
