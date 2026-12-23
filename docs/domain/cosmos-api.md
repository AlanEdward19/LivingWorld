# Rotas do cosmos (`/cosmos/*`) — contrato do cliente (#688)

Só leitura. Mundo sem o bloco `Cosmos`: **404** em todas. O cliente pede uma vez, guarda por `universeId` e faz a conta de
posição sozinho: não há mensagem por quadro. A forma congelada está em `tests/contracts/shape.cosmos-*.json`.

**Unidades**: posição de estrela em anos-luz a partir do centro da galáxia (eixo z = norte galáctico); dentro do sistema, km, kg,
graus, kPa, K e ms de mundo (`timeMs`, o mesmo `TotalMilliseconds` do relógio); massa, raio e luminosidade de estrela em
unidades do Sol; `insolation` 1 = a da Terra.

## `GET /cosmos/universe`
`{ universeId, name, seed, timeMs, galaxy, home: { systemId, bodyId, pos, lat, lon } }`
(`lat`, `lon`: onde o mapa do mundo está no planeta, já em terra). `seed` vem como texto (passa de 2^53). `galaxy` traz a forma (raio, disco, bojo, braços, passo da espiral,
contraste), `name`, `sectorLy`, `maxQueryRadius`, `stars` (estimativa) e `coreId` (buraco negro central).

## `GET /cosmos/systems?sx&sy&sz&r&minLuminosity`
Estrelas dos setores a até `r` (0 a `maxQueryRadius`) do setor pedido; sem `sx, sy, sz`, o de casa. Setor de uma posição = `floor(pos / sectorLy)`.
Exemplo (semente 42, arredondado):
```json
{ "sector": [1333, 0, 2], "r": 0, "sectorLy": 20, "truncated": false, "systems": [
  { "id": "home", "pos": [26660, 10, 55], "class": "G", "tempK": 5772, "radius": 1, "luminosity": 1, "kind": "star", "mass": 1, "giant": false, "name": "Sistema Solar" },
  { "id": "1333.0.2.0", "pos": [26660.1, 19.2, 51.5], "class": "M", "tempK": 3380, "radius": 0.46, "luminosity": 0.025, "kind": "star", "mass": 0.38, "giant": false, "name": null }] }
```
`kind`: `star`, `whiteDwarf`, `neutron`, `blackHole`. `truncated` = passou do teto de estrelas; os setores mais perto vêm primeiro e inteiros.
O id é o endereço e pode ser guardado: vale para sempre neste universo.

## `name`: o que mostrar na tela
O nome declarado no cenário ou, sem ele, um gerado da semente e do id; nunca muda no mesmo universo. Mostre `name`, nunca o id.
- Universo, galáxia e tudo em `/cosmos/systems/{id}` (sistema, estrela, corpos) têm sempre nome. Em casa cada corpo tem o seu ("Dalenor"); fora, o planeta
  é a estrela mais um número romano ("Varelis II") e a lua uma letra ("Varelis II a"). Cometa: "Cometa Ralimar". O centro: "Coração de …".
- Na lista de `/cosmos/systems`, `name` só vem nas declaradas e nas que se destacam a olho nu vistas de casa (magnitude até 2,5): são as que pedem rótulo
  no céu. As outras vêm nulas, e o nome aparece ao abrir o sistema.

## `GET /cosmos/systems/{id}`
`{ id, name, star, ageGyr, blackHole, habitableZone, bodies[], belts[] }`. Id que não existe: 404. Cada corpo:

| Campo | O que é |
|---|---|
| `id`, `parentId`, `kind`, `name` | `sistema_corpo`; pai nulo = gira na estrela; o pai vem antes do filho. `kind`: `rocky`, `dwarf`, `gasGiant`, `iceGiant`, `moon`, `asteroid`, `comet` |
| `a, e, i, node, peri, m0, periodMs` | elementos da órbita no instante 0 (km, graus, ms); plano = a eclíptica do sistema |
| `nodePeriodMs`, `apsisPeriodMs` | precessão do nodo e da longitude do periastro (0 = parada, negativo = retrógrada) |
| `radiusKm, massKg, gravity, insolation, equilibriumTempK, habitable` | gravidade em m/s² |
| `rotationMs, rotation0Deg, axialTiltDeg, axisAzimuthDeg, axisPeriodMs` | rotação sideral e eixo |
| `atmosphere` | `pressure`, `surfaceTempK`, `scaleHeightKm`, `composition[]`, `layers[]` e `colors` (zênite, horizonte, crepúsculo) |
| `rings`, `absoluteMagnitude` | anéis (km do centro, opacidade, cor, semente); brilho total do cometa |
| `civilization` | nulo, ou `species`, `population` e `stage` (nível técnico) |

`belts[]` dá faixa, contagem e semente: o cliente semeia as pedras. `blackHole` dá horizonte, esfera de fótons, raio da sombra, o desvio da
luz a 10 horizontes e, se houver, o disco (bordas e temperatura de pico); a luz que passa a `b` km do centro desvia `2·horizonKm/b` rad.

## `GET /cosmos/events`
Eclipses, cometas, chuvas, impactos, tempestades, supernovas e chegadas numa janela: `docs/domain/cosmos-events.md`.

## A conta de posição (a mesma do motor, `KeplerOrbit`)
Com `t` = tempo do mundo em ms e `volta(t, P)` = `360·(t mod P)/P` (0 se `P` = 0):
```
Ω = node + volta(t, nodePeriodMs)
ϖ = node + peri + volta(t, apsisPeriodMs)        ω = ϖ − Ω
L = node + peri + m0 + volta(t, periodMs)        M = L − ϖ
resolver E em  M = E − e·sen E  (radianos)
x = a·(cos E − e)      y = a·√(1−e²)·sen E
u = x·cos ω − y·sen ω  v = x·sen ω + y·cos ω
pos = ( u·cos Ω − v·cos i·sen Ω ,  u·sen Ω + v·cos i·cos Ω ,  v·sen i )     // z = norte da eclíptica
```
Some a posição do pai. `t mod P` com inteiros mantém a precisão longe da época. Em sombreador: mande `pos` pronta, não `t`.

## Eixo e rotação
`az = axisAzimuthDeg + volta(t, axisPeriodMs)`; o polo norte é `(sen ε·cos az, sen ε·sen az, cos ε)`, `ε = axialTiltDeg`. O meridiano 0 está
`rotation0Deg + volta(t, rotationMs)` à frente do nodo do equador, a direção `(cos(az−90°), sen(az−90°), 0)`, medido para leste. `rotationMs`
negativo = retrógrada. No planeta do mundo o eixo anda para a estação do céu ser a do calendário (que tem dias inteiros por
ano), e a meia-noite do relógio do mundo é a meia-noite do lugar do mapa.
