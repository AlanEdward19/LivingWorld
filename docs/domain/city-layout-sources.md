# De onde vêm os números do traçado (#184)

Cada número de `CityLayoutRules` com a faixa plausível, a fonte e a confiança. "Escolha" quer dizer que não há medida por trás: é do
modelo e pode mudar com uma. 1 célula = 1,5 m. As regras estão em [city-layout](city-layout.md) e [building-size](building-size.md).

| Campo | Padrão | Faixa plausível | Origem | Confiança |
|---|---|---|---|---|
| `SquareRadiusCells` | 5 | 2–10 | escolha: largo de vila pequena | baixa |
| `MaxStreetCells` | 60 (90 m) | 40–300 | escolha; Wharram Percy tem fileiras de 6 a 10 lotes de ~20 m [1] | média |
| `LaneSpacingCells` | 22 (33 m) | 20–60 | escolha: uma travessa a cada dois lotes | baixa |
| `StreetWidthCells` | 3 (4,5 m) | 3–4 | ruas de vila de 4 a 6 m (#214) | média |
| `FrontYardCells` | 1 | 0–4 | os prédios de Wharram fecham um pátio na metade da frente do lote [1]; a medida é escolha | baixa |
| `SideSetbackCells` | 1 | 0–5 | a que dá a largura de lote abaixo | média |
| `FarmerCroftCells` | 3 | 2–30 | o quintal real ("croft") era bem mais fundo que isto; o mapa o encolhe (escolha) | baixa |
| `ArtisanCroftCells` | 2 | 0–10 | escolha: menos terra que o lavrador | baixa |
| `CentralDepthCells` | 5 | 0–10 | escolha: até onde vai o centro sem quintal | baixa |
| `LargeFamilyMembers` | 5 | 5–8 | escolha | baixa |
| `PoorMeansFraction` | 0,5 | 0,4–0,6 | metade da mediana, a linha de pobreza relativa usual | média |
| `RichMeansFactor` | 2,0 | 1,5–3 | escolha | baixa |
| `CroftValuePerCell` | 0,02 | 0–0,1 | escolha | baixa |
| `TrodResidents` | 12 | 5–30 | escolha | baixa |
| `CroftDetourCells` | 4 | 0–10 | escolha: quanto a família anda a mais por um quintal | baixa |
| `PathCells` | 8 (12 m) | 4–20 | escolha: beco da casa de fundo | baixa |
| `ChainedBoundsReachCells` | 6 | 4–12 | escolha: folga entre casas da mesma vila | baixa |

## Largura do lote contra a medida
O laudo de Wharram Percy [1] mede os lotes de casa ("tofts") ao longo da rua:
- **Fileira oeste, lado sul:** cerca de 20 m de largura (p. 55).
- **Fileira oeste, lado norte:** 18,5 m em média, com um de meia largura, uns 9 m (p. 57).

Faixa usada no teste: de meio lote (9 m) a lote inteiro (20 m). No jogo, a frente da casa mais os dois recuos dá **9,0 m** em média nos dois mundos medidos (47 lotes na vila pequena, 149 na cidade média)
(`LotWidths184Tests`): no limite de baixo da faixa. É o lado estreito da faixa: aqui a vila é menor que a real, por desempenho.

## Fonte
[1] A. Oswald, *Wharram Percy Deserted Medieval Village: Archaeological Investigation and Survey*, English Heritage AI/19/2004, parte 3:
https://archaeologydataservice.ac.uk/catalogue/adsdata/arch-1642-1/dissemination/pdf/SNY9458_part3of5.pdf (lido por reconhecimento de texto).
