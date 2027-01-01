# Trens por dado (`Railways`)

Uma linha de trem entre cidades, para jogador e morador. Bloco opcional do cenário; ausente, nada muda no mundo nem no hash. Exemplo inteiro: o trem-bala
de `scenarios/periods/campina-do-poente.json`.

## Uma linha: `Railways.Lines[]` (até 8)
| Campo | O que é | Padrão |
|---|---|---|
| `Id`, `Name` | o id e o nome que a tela mostra | |
| `Path` | o trilho, de 2 a 400 pontos `[x, y]` em células | |
| `Stops[]` | de 2 a 20 paradas, na ordem do trilho: `Name`, `At` (a célula do chão) e `EdgeM` (até onde vai a plataforma) | `EdgeM` 6,4 |
| `Mps`, `Accel` | cruzeiro (5 a 300 m/s) e quanto ganha e perde por segundo | 80; 1,6 |
| `HeightM` | a altura do viaduto (0 a 60 m) | 7 |
| `DwellSeconds`, `Trains` | quanto fica em cada parada e quantos trens há (1 a 6) | 20; 1 |
| `Price` | a passagem: vai para o cofre da cidade em que se embarca | 3 |
| `ReachCells` | a quantas células da parada ainda se embarca | 8 |
| `Colors` | a cor do trem e a da faixa | |

## Quem anda de trem
- **Jogador**: perto da parada, escolhe o destino. Espera o trem chegar, viaja pelo trilho e desce na outra cidade. Não se desce com o trem andando.
- **Morador**: no dia livre, com dinheiro, vai ver um parente da outra cidade ou comer nas lojas dela, e volta no mesmo dia. Leva a lembrança do passeio.
  `TripsPerYear` (10), `StayHours` (3), `Spend` (8) e `WorthCells` (260) dizem quanto, e valem para todas as linhas.

## Como roda
- Onde o trem está sai só do relógio do mundo (`RailTimes`): nada é gravado por trem, e o cliente faz a mesma conta. Ele arranca, corre e freia em cada trecho.
- O viaduto pisa a cada 30 m; por cima de uma rua, vira um pórtico com as pernas nas calçadas.
- O estado guarda só quem está viajando.

## Onde mora
- Motor: `Domain/Railways/RailRules.cs`, `Simulation/Railways/` (`RailSystem`, `RailTrips`, `RailLedger`).
- Cliente: `Scenes/render/rail_clock.gd` (a conta) e `rail_layer.gd` (trilho, estação e trem).
- Testes: `RailwayTests`, `test_rails_1505.gd`.

## O que falta
- O trem não quebra nem atropela, e ninguém trabalha nele.
