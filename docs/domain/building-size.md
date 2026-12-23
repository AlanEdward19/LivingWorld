# Tamanho real: casa, rua, árvore e pessoa na mesma régua (#214, AD-343)

A ADR-0052 fixou 1 célula = 1,5 m, mas a casa inicial seguia 3×3 (4,5 m), a rua tinha 1 célula e a árvore cabia na altura de uma
pessoa. Vista de dentro (1ª e 3ª pessoa), a vila parecia de brinquedo. Agora o motor dimensiona tudo em metros; o cliente só desenha.

## Prédio (`Domain/Cities/Buildings/BuildingSizing`, `Simulation/Cities/BuildingSizes`)
- Na hora da obra, o motor decide a forma (`BuildingShape`, gravada em `Building.Shape` e fixa depois) pelo **uso** (casa, oficina,
  celeiro, salão), por **quem usa** (moradores e meios da família contra a mediana da cidade; vagas da oficina), pelo **material** da
  parede e pelo sorteio do mundo (semente e id: nenhuma casa igual à outra). `Rooms.shapes` do cenário continua valendo e vence.
- **Casa**: vão de madeira 6 m (pedra 7,5 m, metade das casas de pedra), comprimento 7,5 m + 1,2 m por morador além de dois, menos um
  vão (3 m) se pobre, mais um se remediado, ±1 célula, entre 7,5 e 12 m: **4–5 × 5–8 células**. Os andares seguem a regra de sempre
  (a casa de 2 andares abriga 2 domicílios, salvo a casa de uma família abaixo).
- **Oficina** 7,5 × 9 m, **celeiro** 9 × 12 m (até 18 m); um vão a mais a cada 20 vagas. Sem chão seco para o que se quer, o menor do
  mesmo uso (`BuildingSizing.Compact`: casa 6 × 6 m, oficina 7,5 × 9 m, celeiro 9 × 12 m) antes do último degrau, o que cobre rua e
  água (`BuildingPlacementResolver.ResolveSized`); a casa menor vem antes de dividir a casa de outra família. Com a água espalhada
  célula a célula de hoje (~10%; a hidrologia é a #215) não há 12 × 18 m secos: o celeiro grande espera a #215.
- Regras em `CityLayout.Sizes` (`BuildingSizeRules`); nulo = a planta de antes pelo tipo (cenários e testes antigos).
- **Casa de uma família** (#251, AD-368): `Sizes.HouseholdsPerHouse` = 1 (os mundos do menu) faz o sobrado ser de uma família só
  (`DwellingCapacity`; o aperto de `Quarter` segue contando por andar). Na semeadura o lote é reservado no alcance da vila que está
  nascendo (`seedingPopulation` em `CityOccupancy.FindPlacement`): cada família ganha o lote dela na rua; depois, quem sobra pede casa
  e abre lote novo (`BuildWorks`), sem morar no andar de outra. 0 ou ausente = um domicílio por andar (o de antes, a vila de código).

## Rua, lote e alcance da cidade (`CityLayoutRules`, `StreetNetwork`, `CityOccupancy`)
- Principal e travessas com `StreetWidthCells` = 3 (4,5 m; o eixo mais as faixas dos lados, em terra seca livre); a viela segue com
  1 célula (1,5 m). Largo de raio 3 (9 m de lado a lado), principal até 60 células, travessas a cada 22, quintal de lavrador 3 e de
  artesão 2 células.
- O alcance da cidade cresceu com os lotes: a folga em volta do limite (absorção, lote novo, cidade-filha) é ao menos
  `CityRingCells` = 8 (rua + quintais) e a cadeia a partir do miolo é ao menos `ChainCellsPerSqrtPerson` × √população (2,5).
- O mapa gerado dá ~70 células (157 m²) por pessoa (antes 30, da casa 3×3): casa, quintal, rua e a parte do celeiro e da oficina;
  o menor lugarejo tem 30 células de lado (45 m). Os cenários autorados seguem a mesma tabela de
  tamanhos e a rua de 4,5 m (#468): `default` e `periods/medieval` em 120 × 120 células (180 m), `sandbox-casal` em 56 × 56 (84 m).
- `CityLayout.PathLotsKeepFrontYard` (#468): o lote que chega à rua por uma vereda também guarda o recuo da frente. Sem ele, a porta podia
  nascer colada na rua, com a casa em cima da calçada. Ausente = como antes; só o `sandbox-casal` o liga.
- Celeiro do menu: com a água em rio, lago e brejo (#215) há chão seco para o tamanho da turma, maior que 9 × 12 m nos três mundos.

## Árvore (`Domain/Geography/TreeGrowth`, `PlayerNature`)
- Espécie pelo sorteio da célula (sal 7, por peso): carvalho, faia, freixo, bétula, pinheiro, amieiro e bordo, com altura adulta
  mínima e máxima, idade adulta, fração do tronco sem galho e copa em cone (conífera) ou larga (folhosa).
- Idade pelo porte (sal 3, o mesmo da madeira de `Capacity`): 20% das árvores são novas (crescem até a mínima adulta), o resto
  adulta (até a máxima em 150 anos). Adulta: 8–25 m, ≥ 4 vezes uma pessoa de 1,9 m.
- `GET /world/info` → `scale.trees` (`youngShare`, `oldYears`, `species[]`); `scenery.gd` faz a mesma conta (teste de paridade nos dois
  lados) e escala tronco e copa até os metros do motor. O toco fica a 0,5 m.

## Pessoa (`Domain/Population/Body/BodyMeasures`)
- Largura de ombros (biacromial/bideltoide) pela altura e sexo: 0,26 da altura (mulher) e 0,279 (homem), ~0,42–0,49 m no adulto.
  Teste do mundo gerado: a casa comum tem ≥ 6 m de lado e ≥ 10 ombros do adulto mais largo.

## Custo
- Mapa ~2,3× maior e rua de 3 células: mais rotas distintas e A* mais longo. Atalhos exatos (`Mobility.FartherThan` pelo teto,
  `MarketIndex` com piso e teto na mesma hora) cortam um terço das rotas; o resto (≈ 1,25× no sensor frio) está na #469.

## Fontes e confiança
- Casas camponesas da Inglaterra medieval (vilas abandonadas, como Wharram Percy): longhouses e casas de 4–6 m de vão por 8–15 m de
  comprimento, vão por par de esteios ("bay") de ~3–5 m — média; o vão de 6 m da madeira sem pilar no meio — média.
- Ruas de vila medievais de 4–6 m de largura e vielas de ~1,5–2 m — média; quintais ("tofts" e "crofts") atrás das casas — alta.
- Altura de árvores da mata temperada da Europa ocidental (manuais de silvicultura): carvalho, faia e freixo 20–30 m, bétula e
  amieiro 12–25 m, bordo-campestre 8–15 m — alta na ordem de grandeza; idades adultas e fração de tronco escolhidas — baixa.
- Ombros: ANSUR II (2012), bideltoide médio ~0,49 m (homem) e ~0,43 m (mulher) — alta; a fração da altura é escolhida.
