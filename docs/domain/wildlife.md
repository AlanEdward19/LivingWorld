# Vida selvagem, caça e o inverno no corpo (#167)

Bloco opcional `Wildlife` do cenário (`WildlifeRules`). Ausente ou desligado: fauna de antes, hash byte a byte igual.

## O bicho
- Cada animal tem idade e porte. Cresce pela curva de von Bertalanffy (`GrowthDays` = 95% do adulto) e só cruza depois de
  `BreedAgeDays`. Morre de velho em `LifespanDays`.
- O filhote é mais fácil de pegar (`YoungCatchFactor`), tanto para o lobo quanto para o caçador; o peso decide a carne.
- `Shelter`: com poucos animais quase todos estão na toca; com muitos, sobram os que ficam à mostra (`n / (n + Shelter)`).
  É o que impede o lobo de comer o último coelho.
- `RoamCells`: o predador com fome segue o rastro da presa mais próxima; o bando inteiro toma o mesmo rumo no dia.
- `ArrivalsPerYear`: um bando chega de fora do mapa. O mapa é um pedaço de uma região, não uma ilha.
- O bicho morto sai do mundo na virada do ano (`DeadKeptYears`, 0) e fica no arquivo frio. Com o prazo das pessoas (5 anos) havia mil
  mortos para cada vinte vivos.
- A projeção leva porte, se é filhote e o que está fazendo (pastando, fugindo, caçando, dormindo), tudo do estado.

## A caça
- Quem catou lenha hoje não caça: o dia é um só. O preso e o corpo que o jogador conduz também não vão.
- Sai quem tem comida para poucos dias: o desempregado abaixo de `IdleBelowDays`; o empregado só abaixo de `HungryBelowDays`.
- Custa `HoursPerHunt` horas do dia, fome a mais e risco de ferimento; 5% dos acidentes matam (causa `caca`), e quem já está fraco morre do ferimento. A chance depende dos animais ao alcance de casa.
- Os poucos que restam estão nas tocas (`Shelter`, a mesma conta do lobo) e a mata rala desanima quem ia: a caça rareia o
  coelho e raramente acaba com ele. Quando acaba (1 de 10 vilas em 8 anos), a mata se refaz com o bando que chega de fora.
- O animal caçado sai da fauna. A carne é um recurso com validade própria, que cai com o calor, e entra na refeição.
- `Right = Lord`: caçar é crime (`caca_proibida`); o couteiro às vezes pega, a justiça julga, e o medo da corte tira parte da
  vontade de ir. `Right = Free`: qualquer um caça.

## O relento
- Quem não tem casa já corria risco de morrer nas noites abaixo de zero (`RoughSleepDeathPerDegNight`, `climate.md`).
- Novo: `Climate.Weather.RoughSleepContagion`. Em dia de geada, quem não tem casa pega tantas vezes mais as doenças que o frio
  favorece. Ausente = sem efeito.
- Novo: `Climate.Weather.SeasonDeathPerC` (0,0215). A morte sem doença nomeada pesa mais nos meses frios e menos nos quentes,
  com média 1 no ano: muda quando se morre, não quanto.
- Novo: `Climate.Weather.IndoorContagionPerC` (0,043). Nos meses mais frios que a média do ano a gente vive junta dentro de casa e
  a doença que o frio favorece passa mais. O desvio do dia já pesava no perfil da doença.

## De onde vêm os números
| Dado | Valor | Origem |
|---|---|---|
| Coelho adulto | 1,6 kg | 1,2–2 kg ([Mammal Society](https://mammal.org.uk/british-mammals/european-rabbit)) |
| Coelho cruza com | 120 dias | 3–4 meses ([NSW DPI](https://www.dpi.nsw.gov.au/biosecurity/vertebrate-pests/pest-animals-in-nsw/rabbits/rabbit-biology)) |
| Ninhada | 5 | médias de 4 a 6 (mesma busca, várias fontes) |
| Lobo come | 1,7–2,8 kg/dia | lobo de 35 kg ([IOP Kraków](https://www.iop.krakow.pl/pobierz-publikacje,1391)) |
| Morte por °C de frio | 2,15% | de 0,27% (Finlândia) a 2,15% (Atenas, casa pouco aquecida), [Eurowinter 1997](https://doi.org/10.1016/S0140-6736(96)12338-2); estudo moderno |
| Infecção respiratória por °C a menos | 4,3% | recrutas na Finlândia, [Mäkinen 2009](https://pubmed.ncbi.nlm.nih.gov/18977127/) |
| Caça só de quem tem terra | norma `Lord` | qualificação de 40 xelins, 1389 ([Game law](https://en.wikipedia.org/wiki/Game_law)); [free warren](https://en.wikipedia.org/wiki/Free_warren) |

Os números com link vêm do resumo da busca; o texto completo não foi lido.

**Escolhidos, sem fonte conferida:** `Shelter`, `RoamCells`, chegadas, ninhada e idade de cruza do lobo, longevidades, parte
comível, chance por hora, acidente e a parte dele que mata, couteiro, medo da corte, validade da carne e `RoughSleepContagion` (3).

## O que se mede
`WildlifeVillageTests` (pares da mesma seed) e `PredatorPreyCenturyTests` (20 seeds × 100 anos): a caça põe carne na mesa e
rareia o coelho; o lobo some e volta; o inverno mata e adoece mais que o verão, e mais ainda sem teto.

## Limites
- A praga de coelho na lavoura, a pele como mercadoria e o lobo perto de gente e rebanho não existem ainda (#943).
- Lugar da hora, aparência e habitat das espécies: [nature-by-data.md](nature-by-data.md).
- Veado e javali podem entrar por cenário (`Species` + `Life`); os presets só trazem coelho e lobo.
