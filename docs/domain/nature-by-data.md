# Mar, bichos e flora por dado (#1427)

O que se vê da natureza sai de dados que um jogador também pode escrever. O motor manda; o cliente só monta e mexe.

## Mar (`Relief.Sea`)
Bloco opcional das regras de relevo; sem ele, o relevo é o de sempre, byte a byte.

| Campo | O que é |
|---|---|
| `DistanceM` | Do centro da vila até a linha da água, vale abaixo |
| `LevelBelowVillageM` | Quanto o mar fica abaixo do terraço da vila |
| `WiggleM` | Quanto a costa serpenteia |
| `BeachSlope`, `BeachWidthM` | A inclinação e a largura da praia onde o vale chega |
| `CliffHeightM` | Terreno mais alto que isto vira costão |
| `MaxDepthM` | Fundo do mar aberto |
| `Islets` | Ilhas: `AlongM`, `OffshoreM`, `RadiusM`, `HeightM` |

- `Covers[].MaxSeaDistanceM` põe areia e coqueiral só perto da água.
- Água do mar não se bebe: poço, balde e sede procuram água doce (`WorldMap.IsFresh`).
- Dá para entrar até 1 m de fundo (`MapGeology.WadeM`). Dali em diante ninguém entra: a regra é uma só (`MapGeology.CanWade`) para o passo, a rota e a volta. Quem cai no fundo sai pela beira mais perto. Nadar ainda não existe.
- O cliente recebe `seaLevelMeters` e `sea` em `GET /world/relief`. Uma folha só cobre o mapa e a borda (`sea_renderer.gd`); o horizonte usa a mesma conta de cor.

## Onde o bicho está nesta hora (`AnimalRoutine`)
A posição salva é a toca. O lugar da hora sai de quem o bicho é e do relógio, sem nada novo no save.
- Dorme na toca; acordado, muda de pasto a cada 2 horas dentro do território. O bando escolhe junto.
- Com gente a menos de `AlertCells`, corre para longe, e de onde parou continua fugindo (`FleeMemory`, fora do save); só volta quando o caminho está livre. Quem tem `Shelter` às vezes se agacha e espera; o encurralado também.
- Ave voa (`FlyingShare`), peixe nada. A caça e a predação seguem pela conta do dia.
- Não sai do seu meio: o de terra não cruza rio nem mar, o da água não passa por ilha nem raso, a ave sobe acima da encosta e do telhado.
- O retrato da cidade leva os bichos até 64 células além da borda dela.

## Lugar e aparência da espécie (`Wildlife.Species[]`)
- `Habitat`: `Medium` (`Land`, `Air`, `Water`), `Terrains`, distância do mar, `MinWaterDepthM` (água doce conta 1 m), `HomeRangeCells`, `Herd`, `FlyingShare`. Vale para nascer, migrar e andar.
- `Look`: `Body` (`quadruped`, `turtle`, `serpent`, `bird`, `fish`), medidas em metros, partes em fração do comprimento, chifre, asa, passo e três cores.
- Sem `Look`, vale o de `scenarios/catalog/nature.json`; sem nome lá, um quadrúpede do tamanho do peso.
- `Wildlife.Looks[]` dá aparência a espécies pelo nome, sem repetir o corpo delas. O catálogo tem a mesma forma do bloco.

## Flora de chão (`Wildlife.Plants[]`)
- Hoje só a Enseada mostra a do catálogo (`Wildlife.CatalogPlants: true`): falta medir o FPS do vale. Para todos: `PlantsEverywhere: true` em `nature.json`.
- `Form` (`grass`, `flower`, `fern`, `bush`, `reed`, `creeper`), altura, largura e cores.
- Onde nasce: `Terrains`, `Light` (`open`, `wood`, `any`), `MaxWaterDistanceM`, distância do mar.
- Quanto: `Density` (pés por célula) e `PatchM` (tamanho da mancha). Quando: `BloomSeasons` e `Evergreen`.
- Não nasce na pedra à mostra nem com o pé na água. Cada forma vem de uma camada só: o capim baixo é o de `ground_cover.gd`.
- Longe, a planta miúda não é plantada e as outras usam uma malha simples. `LW_FLORA=0` desliga tudo, para medir.
- É só aparência. O pasto que se come e a árvore que se corta são os do motor.

## Por pacote
O bloco `Wildlife` é aberto aos pacotes ([packs.md](packs.md)): `Species` e `Life` casam por `Species`, `Plants` por `Id`, e `Looks` se soma.
Num mundo sem o bloco, `Enabled: true` é obrigatório, e a lista do pacote vale no lugar da padrão.

## Limites
- Ondas e maré são só do desenho; não há corrente nem barco. Pesca-se da beira do mar como da do rio (`Fishing`).
- A caçada do lobo ao coelho acontece pela conta do dia, não em cena.
