extends RefCounted
## #257: quantos moradores de fundo se desenham na rua, pela opção "Gente na rua": os mais perto da câmera têm a vez. Quem fica sem desenho continua na conta do motor (e na memória do
## cliente): é só desenho.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Grid := preload("res://Scenes/grid.gd")

const MOST := [25, 60, 160]
const EVERY := 0.5 ## segundos entre duas escolhas
const KEEP := 0.8 ## quem já está desenhado conta como mais perto: ninguém pisca na beira do teto

var drawn: Dictionary = {} ## id -> true
var _left := 0.0


static func is_background(info: Variant) -> bool:
	return info is Dictionary and bool(info.get("background", false))


static func most() -> int:
	return MOST[clampi(Levels.of("crowd"), 0, MOST.size() - 1)]


## Cabe mais este agora? (quem não cabe espera a próxima escolha)
func admits(id: int, info: Dictionary) -> bool:
	return not is_background(info) or drawn.has(id) or drawn.size() < most()


func took(id: int, info: Dictionary) -> void:
	if is_background(info):
		drawn[id] = true


## Onde ele está agora, pela rota e pelo relógio dela (horas de mundo), sem figura nenhuma.
static func spot(info: Dictionary, tick: float) -> Vector2:
	var route: Array = info.get("route", [])
	if route.is_empty():
		return Vector2(info.cell)
	var span: float = maxf(float(info.arrival) - float(info.departed), 0.000001)
	return Vector2(route[clampi(roundi((tick - float(info.departed)) / span * (route.size() - 1)), 0, route.size() - 1)])


## De tempos em tempos: [quem entra, quem sai]. Vazio fora da hora.
func choose(npcs: Dictionary, tick: float, eye: Vector3, delta: float) -> Array:
	_left -= delta
	if _left > 0.0:
		return [[], []]
	_left = EVERY
	var near: Array = []
	var at := Vector2(eye.x, eye.z) / Grid.CELL
	for id in npcs:
		if is_background(npcs[id]):
			near.append([spot(npcs[id], tick).distance_to(at) * (KEEP if drawn.has(id) else 1.0), id])
	near.sort()
	var wanted := {}
	for i in mini(near.size(), most()):
		wanted[near[i][1]] = true
	var out: Array = drawn.keys().filter(func(id): return not wanted.has(id))
	for id in out:
		drawn.erase(id)
	return [wanted.keys().filter(func(id): return not drawn.has(id)), out]
