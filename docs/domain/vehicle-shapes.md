# Forma de veículos (e de qualquer coisa feita de peças)

Um modelo de veículo é só dado. Os que o jogo traz estão em `scenarios/catalog/vehicles.json`, um catálogo só para todos os
mundos; `Home.haul.fleet` diz, por id, quais existem no mundo. Um cenário ou pacote acrescenta o seu em `Home.haul.vehicles`
(mais o id em `fleet`); com o id de um pronto, o dele vence inteiro.
O motor lê os números, o cliente monta a malha das peças. O editor 3D (#1430) usa este mesmo formato.

**Eixos**: metros; frente em `+x`, cima em `+y`, direita em `+z`; origem no chão, no meio do veículo.

## O veículo
| Campo | O que é |
|---|---|
| `sizeM` | [comprimento, largura, altura]: a vaga e a rota saem daqui |
| `massKg`, `turnRadiusM`, `mps`, `litersPer100` | massa, raio de curva, velocidade, consumo por 100 km |
| `seats`, `wheels`, `trunkKg`, `trunkLiters` | lugares (com quem dirige), rodas, carga |
| `price`, `lifeYears`, `colors`, `weight` | preço, vida em anos (o desgaste), cores à venda, o quanto é comum |
| `open`, `minAge`, `trades`, `tradeOnly` | quem vai nele se molha; idade; ofícios a que serve; só eles o têm |
| `usePoints` | `drive` (com `pose`: `steer`, `sit`, `straddle`, `pedal`), `hands`, `feet`, `ride` (carona) |
| `shape` | as peças, até 120 |

Em `drive` e `ride`, `offset` é o alto do assento; em `hands`, a pegada; em `feet`, onde o pé apoia.

## A peça
| Campo | Valores |
|---|---|
| `shape` + `size` | `box` [comp., alt., larg.] · `cylinder` [raio, alt.] · `sphere` [raio] · `capsule` [raio, alt.] · `wheel` [raio, larg.] · `cabin` [comp., alt., larg.] |
| `offset`, `rotation` | centro da peça (m); giro em graus nos três eixos |
| `color`, `accent` | 6 dígitos hexadecimais; `accent` é o aro da roda |
| `material` | `paint` (leva a cor do veículo), `metal`, `light`, `plastic`, `wood`, `rubber`, `fabric`, `glass` |
| `symmetry` | `z` repete do outro lado, `x` atrás, `xz` nos quatro cantos |
| `taper` | [frente, trás, lados]: quanto o topo recolhe (só `box` e `cabin`) |
| `spokes`, `posts` | raios da roda; colunas da cabine por lado |
| `motion` | `spin` ou `swing`: `pivot` [x, y], `radPerM` por metro andado, `deg` e `phaseDeg` |
| `name`, `breaks`, `strengthJ` | nome; como cede (`dent`, `loose`, `shatter`) e com que energia em joules |

`wheel` gira sozinha com a distância. `cabin` já traz vidro, colunas e teto.

## Exemplo: um carrinho de mão
```json
{"id": "handcart", "name": "Carrinho", "trunkKg": 60, "trunkLiters": 200, "mps": 1.2, "color": "7a5636",
 "sizeM": [1.4, 0.7, 0.9], "massKg": 18, "seats": 1,
 "shape": [
  {"shape": "box", "size": [0.8, 0.3, 0.6], "offset": [0, 0.5, 0], "color": "7a5636", "material": "wood",
   "taper": [-0.1, 0, 0], "name": "bed", "breaks": "dent", "strengthJ": 400},
  {"shape": "wheel", "size": [0.2, 0.06], "offset": [0.5, 0.2, 0], "color": "17181a", "material": "rubber"}]}
```

## Quem usa
- Cenário: a frota vale **só onde o cenário a pede** (`Home.haul.fleet` e `Home.haul.pick`); os outros mundos seguem com o
  carro único do catálogo (`car`). Hoje pedem: Campina do Poente e Noite do Berço.
  O mundo salvo antes disso segue com o carro único: a frota é de mundo novo, para o hash do que foi salvo continuar valendo.
- Motor: `VehicleLoader` confere e diz a peça errada (`Home.haul.vehicles[2].shape[7].size: ...`);
  `Vehicles` escolhe o de cada casa por `Home.haul.pick` (bolso, família, ofício, gosto) e o grava na casa.
- Cliente: `vehicle_shape.gd` faz uma malha por modelo (cor, desgaste e giro são por carro, sem malha nova);
  `vehicle_rider.gd` senta a pessoa nos `usePoints`.
- Ver todos lado a lado: `godot --path client/godot -s res://Scenes/dev/vehicle_yard.gd -- <pasta>`.
