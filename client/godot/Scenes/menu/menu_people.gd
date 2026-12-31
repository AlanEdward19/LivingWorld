extends Node3D
## #575: a gente que anda pelas ruas do fundo do título, com o corpo do jogo (`npc_actor.gd`). É só cena de título: um punhado fixo de
## figuras, que não são pessoas de mundo nenhum, seguindo as ruas de célula em célula; quem não acha rua anda entre as casas. O passeio
## sai do sorteio por célula (`Scenery.cell_hash`), sem `randf`: abrir o jogo de novo mostra a mesma tarde.

const FirstDraw := preload("res://Scenes/render/first_draw.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Grid := preload("res://Scenes/grid.gd")
const Scenery := preload("res://Scenes/scenery.gd")

const COUNT := 9
const PACE_M := 1.1 ## metros por segundo: um passo de fim de tarde
const STEPS := [Vector2i(1, 0), Vector2i(0, 1), Vector2i(-1, 0), Vector2i(0, -1)]
const REST := 0.12 ## chance de parar um instante ao chegar a uma célula
const REST_S := 3.0

var walkers: Array = [] ## {actor, at, dir, wait, turn}
var _free: Dictionary = {} ## células em que se anda
var _spots: Array = []


## As células em que se anda: as ruas; sem rua bastante, o chão livre em volta das casas.
static func ground_of(place: Dictionary) -> Dictionary:
	var taken := {}
	for id in place.buildings:
		var info: Dictionary = place.buildings[id]
		for entry in info.footprint:
			taken[info.cell + entry.cell] = true
	var out := {}
	for cell: Vector2i in place.roads:
		if not taken.has(cell) and not place.rivers.has(cell):
			out[cell] = true
	if out.size() >= COUNT * 3:
		return out
	for cell: Vector2i in taken:
		for y in range(-2, 3):
			for x in range(-2, 3):
				var near := cell + Vector2i(x, y)
				if not taken.has(near) and not place.rivers.has(near) and place.terrain.has(near):
					out[near] = true
	return out


var _plain := FirstDraw.is_first() ## #1188: na primeira vez da máquina o título não para à espera da placa: a vila dele abre com os bonecos


func _init(place: Dictionary) -> void:
	name = "People"
	_free = ground_of(place)
	var eye: Vector2 = place.focus + Vector2(sin(place.angle), cos(place.angle)) * float(place.reach) * 0.8 # do lado de cá da vila, onde se veem
	_spots = _free.keys().filter(func(c: Vector2i) -> bool: return (Vector2(c) - eye).length() < float(place.reach) * 0.7)
	if _spots.size() < COUNT:
		_spots = _free.keys()
	_spots.sort_custom(func(a: Vector2i, b: Vector2i) -> bool: return Scenery.cell_hash(a, 575) < Scenery.cell_hash(b, 575))


## Mais uma pessoa por chamada (uma por quadro na montagem); false quando já estão todas.
func add_one() -> bool:
	var i := walkers.size()
	if i >= mini(COUNT, _spots.size()):
		return false
	var actor := NpcActor.new()
	actor.plain = _plain
	add_child(actor)
	actor.setup(5750 + i, _spots[i], -1, null)
	actor.apply_observable({"age": [34, 9, 41, 27, 63, 22, 38, 11, 52][i % 9], "sex": "Female" if i % 2 == 0 else "Male", "profession_id": i})
	actor.position = Grid.to_world(_spots[i])
	walkers.append({"actor": actor, "at": _spots[i], "dir": STEPS[i % 4], "wait": 0.0, "turn": i})
	return true


## A próxima célula: em frente de preferência, às vezes dobra, só volta no fim da rua.
func next_cell(at: Vector2i, dir: Vector2i, turn: int) -> Vector2i:
	var side := Vector2i(-dir.y, dir.x) if Scenery.cell_hash(at, turn) < 0.5 else Vector2i(dir.y, -dir.x)
	var order: Array = [dir, side, -side, -dir]
	if Scenery.cell_hash(at, turn + 91) < 0.18:
		order = [side, dir, -side, -dir]
	for way: Vector2i in order:
		if _free.has(at + way):
			return at + way
	return at


func step(delta: float) -> void:
	for w in walkers:
		var actor = w.actor
		if not actor.is_moving():
			w.wait -= delta
			if w.wait <= 0.0:
				_send(w)
		actor.advance(delta)


func _send(w: Dictionary) -> void:
	w.turn += 1
	if Scenery.cell_hash(w.at, w.turn + 7) < REST and w.wait > -0.5:
		w.wait = REST_S
		return
	var to := next_cell(w.at, w.dir, w.turn)
	if to == w.at:
		w.wait = REST_S
		return
	w.dir = to - w.at
	w.at = to
	var goal := Grid.to_world(to)
	w.actor.glide_to(goal, w.actor.position.distance_to(goal) / Grid.units(PACE_M))
	w.wait = 0.0
