# Tectônica do planeta (#310, ADR-0064, AD-285)

Fase 2 do épico do planeta (#313), depois da astronomia ([planet-astronomy.md](planet-astronomy.md)). As placas são **dado do
cenário** (`TectonicsRules`, bloco `Climate.Weather.Planet.Tectonics`); o relevo em escala de continente, a terra e o mar, o
vulcão, o sismo e a rocha **saem delas** (`PlanetTectonics`, puro, em `LivingWorld.Domain/Tectonics`).

## O dado (`TectonicsRules`, padrões = Terra)
| Campo | Terra | Papel |
|---|---|---|
| `PlateCount` / `Plates` | 12 sorteadas | placas pela semente do mapa; ou declaradas (centro, velocidade e rumo no centro, continental) |
| `ContinentalPlateFraction`, `ContinentalFraction` | 0,55; 0,40 | quantas placas carregam continente; área de crosta continental |
| `Min/MaxPlateSpeedCmPerYear` | 1–10 | velocidade no centro (rotação rígida, ω = centro × v) |
| `HotspotCount` | 10 | plumas do manto (Havaí, Islândia) |
| `GridLongitudeCells` × `GridLatitudeCells` | 180 × 90 | células de 2° (~222 km): escala de continente |
| `ContinentElevationM`, `InteriorReliefM`, `ShelfDepthM`, `MarginWidthKm` | 400; 350; 130; 800 | continente, interior, plataforma e margem passiva |
| `RidgeDepthM`, `SubsidenceMPerSqrtMyr`, `MaxOceanDepthM`, `MaxOceanAgeMyr` | 2.500; 350; 6.000; 200 | fundo pela idade (Parsons e Sclater 1977) |
| `CollisionUpliftMPerCmPerYear`, `CollisionHalfWidthKm` | 900; 500 | cordilheira de colisão (Himalaia) |
| `ArcUpliftMPerCmPerYear`, `ArcHalfWidthKm`, `ArcGapKm`–`ArcMaxKm` | 700; 400; 60–350 | arco vulcânico na placa de cima (Andes, Japão) |
| `TrenchDepthM`, `RiftDepthM`, `HotspotUpliftM` | 3.000; 1.200; 5.500 | fossa, rifte, ponto quente |
| `SeismicBeltKm`, `DivergentSeismicShare` | 400; 0,3 | faixa sísmica; dorsal treme menos |
| `SiteLongitudeDeg`, `AltitudeStepM` | 0; 154 | lugar do mapa local; degrau de altitude (6,5 °C/km) |

Limites físicos validados na borda (`PlanetTectonics.Validate`); fora deles o cenário falha apontando o campo. O `RadiusKm` da
#309 entra: as larguras são em km, então o raio decide quantas células uma cordilheira ou faixa sísmica ocupa.

## O modelo (`PlanetTectonics.Generate`)
1. **Placas**: Voronoi esférico dos centros, borda deformada por ruído suave (sem placa em linha reta).
2. **Limites**: velocidade relativa entre células vizinhas de placas diferentes. Componente normal domina → convergente
   (fechando) ou divergente (abrindo); a tangencial domina → transformante.
3. **Crosta continental**: só nas placas continentais, do centro para fora (com ruído de costa) até a fração declarada.
4. **Idade do fundo**: distância à dorsal da própria placa ÷ meia taxa de abertura; profundidade = 2.500 + 350·√idade.
5. **Relevo** pela causa: continente com rampa da margem passiva; colisão (continente × continente) levanta dos dois lados;
   subducção (oceano sob continente; entre oceanos desce o mais velho) põe fossa na placa que desce e arco na de cima; rifte
   afunda o continente que se abre; ponto quente levanta ilha ou planalto. Teto: 8.849 m.
6. **Forma, rocha, vulcão, sismo**: dorsal, fossa, arco, cordilheira, rifte, ponto quente, plataforma, planície, fundo;
   ígnea (fundo, vulcão), metamórfica (cordilheira), sedimentar (resto do continente), idade do cráton ao fundo. **Vulcão só**
   em arco, rifte, dorsal e ponto quente; **sismo só** na faixa dos limites, pela velocidade relativa.

Nível do mar em 0 m (`Planet.Ocean.SeaLevelM` o move, [planet-ocean.md](planet-ocean.md)). Tudo determinístico pela semente (fluxo derivado; o sorteio do mapa local não muda).

## Quem lê (consumidores)
| Saída | Consumidor |
|---|---|
| Terra × mar no lugar | `MapScenarioLoader`: o mapa local fica na latitude do tempo e em `SiteLongitudeDeg`; se é mar, vai para a terra mais próxima na mesma latitude (falha se a latitude é toda mar) |
| Altitude do lugar | `MapGenerator`: base em degraus de 154 m → `MapCell.Altitude` → temperatura base (`DeriveBase`, 1 °C por degrau) → tempo (`WeatherSystem`), conforto (`EnvironmentTemperatureMechanic`) |
| Relevo da vizinhança | amplitude do sorteio de altitude por célula (0–9 degraus): serra acidentada, planície plana → custo de subir (`MovementCost`, ruas) |
| Vulcão, sismo | **futuro**: #317 (terremoto e erupção como evento) |
| Rocha e idade | **futuro**: #308 (subsolo, minério onde a geologia diz) |

Sem `Tectonics` o mapa é o de antes **byte a byte** (o mesmo sorteio; hashes e goldens iguais). Com tectônica muda só a
altitude: terreno, bioma, água e recursos são os mesmos sorteios. Mapa autorado (`Cells`) não muda.

## Medido
Terra (padrão), sementes 42/7/1234: terra 33,8/34,1/35,0% (Terra 29%), crosta continental 40%, máximo 7.184/7.512/6.370 m,
fossa −8.936/−8.581/−8.999 m. Geração 180 × 90: mediana 88–101 ms (3 × 3 execuções, `PlanetTectonicsCostTests`), uma vez por
carga de mundo, nunca no tick. Semente 42 (`^` cordilheira, `A` arco, `=` fossa, `~` dorsal, `v` rifte, `*` ponto quente,
`#` terra, `:` plataforma, `n` planalto, espaço = fundo):
```
##########################################nn^^^^^^^^^^^^^^n#
::   AA   :###############################^n################
       A      ##########**#############:::################::
       A         #################::::#  AA      := A######:
:          ~~ ~~~    : :### ::~~~       ~            #######
~~~    *              *     ~                       A     ~ 
                       ~*  A       ~~:=:##           ~~~    
       :#                  =:AA    ~:###: A##v ~~   ~       
   A #####A   *            =#####A=:#####::#######:         
  ~#########                =#######v###^#########:         
 :##########:A               A##:  :  ~= :########v~        
:##########:   A              A####:AA   :##########    A ~ 
 ::########:                   AA^^#################  #####v
:  ::=:   ====  =AA     AAA =##############################:
########::                   ::#############################
```

## Ver também
[planet-astronomy.md](planet-astronomy.md) · [world-map.md](world-map.md) · [climate.md](climate.md) ·
[ADR-0064](../adr/ADR-0064-tectonica-do-planeta.md)
