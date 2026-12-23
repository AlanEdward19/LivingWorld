extends Node3D
## #869: o incêndio visto de dentro da casa aberta (telhado cortado ou 1ª pessoa). O motor diz onde o foco começou (`seat`: andar e célula), a força
## das chamas (`heat`) e quanto já se foi (`burnt`); a planta dele diz por onde o fogo anda: célula a célula, só pelo vão que não tem parede. A fumaça
## enche o cômodo do forro para baixo e passa pela porta. Só o andar à vista é desenhado: até quatro lotes (chamas, fumaça, chão queimado) e uma luz com
## a sombra das paredes. O nó só existe com a casa aberta em chamas; nada aqui guarda estado do mundo.

const Grid := preload("res://Scenes/grid.gd")
const Shaders := preload("res://Scenes/render/fire_shaders.gd")
const WallPanels := preload("res://Scenes/wall_panels.gd")

const MAX_FLAMES := 72
const MAX_SMOKE := 32
const MAX_CHAR := 64
const PER_CELL := 3 ## chamas por célula em fogo
const PEOPLE_EVERY := 0.2 ## segundos entre duas olhadas em quem está na casa
const BODY := 0.28 ## unidades em volta do corpo em que não nasce chama
const SWAY := 0.13 ## o quanto a ponta balança (o shader: 0,25 da largura para cada lado; largura até 0,52)
const STAIR_STEPS := 2 ## passos que a escada custa ao fogo
const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]

var view ## InteriorView
var flames: MultiMeshInstance3D
var smoke: MultiMeshInstance3D
var ash: MultiMeshInstance3D
var light: OmniLight3D
var fire: Dictionary = {}
var burning: Array = [] ## células (locais) em chamas no andar à vista, na ordem em que o fogo chegou
var drawn := {"flames": [], "smoke": []} ## o que foi para os lotes ([[Transform3D, Color]]): o teste mede a geometria daqui
var _order: Array = [] ## [Vector3i(x, y, andar)] na ordem em que o fogo chega
var _steps: Dictionary = {} ## Vector3i -> passos desde o começo
var _open: Dictionary = {} ## andar -> {célula: [vãos livres, um bit por direção de DIRS]}
var _plan_key := []
var _key := []
var _bodies: Array = [] ## células com gente agora: ali não há chama
var _clock := 0.0
var _daylight := 1.0


func _init(p_view) -> void:
	name = "HouseFire"
	view = p_view
	flames = Shaders.multi("Flames", Shaders.FLAME_CODE, 3)
	smoke = Shaders.multi("RoomSmoke", Shaders.ROOM_SMOKE_CODE, 2, BoxMesh.new())
	ash = Shaders.multi("Char", Shaders.SOOT_CODE, 0)
	light = OmniLight3D.new()
	light.name = "Glow"
	light.light_color = Color("ff8a3a")
	light.shadow_enabled = true # a luz não passa para o cômodo ao lado: a mesma sombra barata do abajur (#306)
	light.omni_shadow_mode = OmniLight3D.SHADOW_DUAL_PARABOLOID
	light.shadow_bias = 0.08
	light.light_specular = 0.0 # um ponto de luz no lugar de um fogo inteiro: sem bola de brilho no vidro
	light.shadow_caster_mask = view.LAMP_SHADOW_LAYER
	for node in [ash, smoke, flames, light]:
		add_child(node)


## Chamado a cada quadro com a casa em chamas: só refaz os lotes quando o fogo, o andar, a obra ou quem está na casa mudou.
func show_fire(p_fire: Dictionary) -> void:
	fire = p_fire
	var plan_key := [int(fire.id), fire.get("seat", {}), view.origin, view.floor_count, view.floor_nodes.get(0)]
	if plan_key != _plan_key:
		_plan_key = plan_key
		_key = []
		_spread()
	var key := [int(fire.heat), int(fire.burnt), int(view.current_floor)]
	if key != _key:
		_key = key
		_bodies = _people()
		_rebuild()


func set_daylight(value: float) -> void:
	if absf(value - _daylight) > 0.01:
		_daylight = value
		(smoke.material_override as ShaderMaterial).set_shader_parameter("light", lerpf(0.16, 1.0, value))


## Vista de dentro (olho no cômodo) a fumaça fecha a vista; de cima, com a casa cortada, ainda se lê o cômodo.
func set_inside(inside: bool) -> void:
	(smoke.material_override as ShaderMaterial).set_shader_parameter("cap", 0.94 if inside else 0.6)


func _process(delta: float) -> void:
	var t := Time.get_ticks_msec() / 1000.0
	light.light_energy = float(light.get_meta("energy", 0.0)) * (0.84 + 0.1 * sin(t * 9.3) + 0.07 * sin(t * 21.7 + 1.3) + 0.05 * sin(t * 37.0))
	_clock += delta
	if _clock < PEOPLE_EVERY:
		return
	_clock = 0.0
	var bodies := _people()
	if bodies != _bodies:
		_bodies = bodies
		_rebuild()


## As células (locais) do andar à vista em que há alguém, com folga para o corpo: a chama não nasce em cima de ninguém.
func _people() -> Array:
	var out := {}
	for actor in view.occupant_nodes.values():
		if is_instance_valid(actor) and actor.visible:
			var at := Vector2(actor.position.x, actor.position.z) / Grid.CELL - Vector2(view.origin)
			for corner: Vector2 in [Vector2(-BODY, -BODY), Vector2(BODY, -BODY), Vector2(-BODY, BODY), Vector2(BODY, BODY)]:
				out[Vector2i((at + corner).floor())] = true
	var cells := out.keys()
	cells.sort()
	return cells


# ---------------------------------------------------------------- por onde o fogo anda

## A ordem em que o fogo toma a casa: largura pela planta do motor, do lugar em que começou; a parede fecha, a porta e a escada deixam passar.
func _spread() -> void:
	_order = []
	_steps = {}
	_open = {}
	var stairs := {}
	for level: int in view._plans:
		var plan: Dictionary = view._plans[level]
		var shut := {}
		for wall in view.walls_by_level.get(level, []):
			shut[WallPanels.edge_key(wall.a, wall.b)] = true
		var open := {}
		for cell: Vector2i in plan:
			if WallPanels.is_wall(int(plan[cell])):
				continue
			if int(plan[cell]) == view.STAIR:
				stairs[Vector3i(cell.x, cell.y, level)] = true
			var free := 0
			for i in DIRS.size():
				var next := cell + DIRS[i]
				var edge := WallPanels.edge_key(cell, next) if cell.y < next.y or (cell.y == next.y and cell.x < next.x) else WallPanels.edge_key(next, cell)
				if plan.has(next) and not WallPanels.is_wall(int(plan[next])) and not shut.has(edge):
					free |= 1 << i
			open[cell] = free
		_open[level] = open
	var start := _start()
	if start.z < 0:
		return
	var queue: Array = [[start, 0]]
	while true:
		while not queue.is_empty():
			var here: Array = queue.pop_front()
			var at: Vector3i = here[0]
			if _steps.has(at):
				continue
			_steps[at] = here[1]
			_order.append(at)
			var free: int = _open[at.z][Vector2i(at.x, at.y)]
			for i in DIRS.size():
				if free & (1 << i):
					queue.append([Vector3i(at.x + DIRS[i].x, at.y + DIRS[i].y, at.z), int(here[1]) + 1])
			if stairs.has(at):
				for up: int in [1, -1]:
					if stairs.has(at + Vector3i(0, 0, up)):
						queue.append([at + Vector3i(0, 0, up), int(here[1]) + STAIR_STEPS])
		var left = _unreached() # cômodo fechado na planta, andar sem escada: o fogo passa pela madeira, por último
		if left == null:
			break
		queue.append([left, (int(_steps[_order.back()]) if not _order.is_empty() else 0) + 4])
	var salt := int(fire.id)
	var wobble := func(at: Vector3i) -> float: return float(_steps[at]) + float(hash([at, salt]) & 0xff) / 256.0 * 1.4
	_order.sort_custom(func(a, b):
		var x: float = wobble.call(a)
		var y: float = wobble.call(b)
		return x < y if x != y else a < b)
	_order.erase(start)
	_order.push_front(start)


## Onde o motor diz que começou; sem isso (servidor antigo) ou fora da planta, a célula livre mais perto do meio do térreo.
func _start() -> Vector3i:
	var seat: Dictionary = fire.get("seat", {})
	if not seat.is_empty() and _open.get(int(seat.level), {}).has(seat.cell):
		return Vector3i(seat.cell.x, seat.cell.y, int(seat.level))
	var level := clampi(int(seat.get("level", 0)), 0, maxi(0, view.floor_count - 1))
	var cells: Array = _open.get(level, {}).keys()
	if cells.is_empty():
		return Vector3i(0, 0, -1)
	var goal: Vector2 = Vector2(seat.cell) if not seat.is_empty() else Vector2(view.center().x, view.center().z) / Grid.CELL - Vector2(view.origin)
	cells.sort_custom(func(a, b): return Vector2(a).distance_squared_to(goal) < Vector2(b).distance_squared_to(goal) if Vector2(a).distance_squared_to(goal) != Vector2(b).distance_squared_to(goal) else a < b)
	return Vector3i(cells[0].x, cells[0].y, level)


func _unreached():
	for level: int in _open:
		for cell: Vector2i in _open[level]:
			if not _steps.has(Vector3i(cell.x, cell.y, level)):
				return Vector3i(cell.x, cell.y, level)
	return null


## Quantas células ardem e desde qual: o fogo avança com o calor e com o que já se foi, e larga o que já queimou. [primeira, quantas]
static func front(total: int, heat: float, burnt: float) -> Vector2i:
	if total <= 0:
		return Vector2i.ZERO
	var count := maxi(1, int(ceilf(total * clampf(heat * 0.75 + minf(burnt, heat) * 0.35, 0.0, 0.85))))
	return Vector2i(clampi(int(total * burnt * 0.45), 0, total - count), count)


## Quanto a fumaça já encheu a `steps` passos do começo: 0 nada, 1 do forro ao chão. `up` = andares acima do fogo: ela sobe, quase não desce.
static func fill_of(heat: float, burnt: float, steps: int, up: int) -> float:
	var level := clampf(heat * 1.15 + burnt * 0.45, 0.0, 1.0)
	var fill := level - float(steps) * lerpf(0.06, 0.012, level) * (0.6 if up > 0 else 1.0)
	return clampf(fill * (1.0 if up >= 0 else 0.25), 0.0, 1.0)


# ---------------------------------------------------------------- desenho

func _roll(cell: Vector2i, i: int, salt: int) -> float:
	return float(hash([int(fire.id), cell, i, salt]) & 0xffff) / 65536.0


func _rebuild() -> void:
	var level: int = view.current_floor
	var heat := clampf(float(fire.heat) / 1000.0, 0.0, 1.0)
	var burnt := clampf(float(fire.burnt) / 1000.0, 0.0, 1.0)
	var span := front(_order.size(), heat, burnt)
	burning = []
	var charred: Array = []
	for i in mini(_order.size(), span.x + span.y):
		var at: Vector3i = _order[i]
		if at.z == level:
			charred.append(Vector2i(at.x, at.y))
			if i >= span.x:
				burning.append(Vector2i(at.x, at.y))
	var base := level * Grid.floor_height()
	var tongues: Array = []
	var each := mini(PER_CELL, maxi(1, MAX_FLAMES / maxi(1, burning.size())))
	for cell: Vector2i in burning:
		if cell not in _bodies:
			for i in each:
				tongues.append(_tongue(cell, i, base, heat))
	drawn.flames = tongues
	Shaders.fill(flames, tongues, MAX_FLAMES)
	var marks: Array = []
	for cell: Vector2i in charred:
		var size := 0.86
		var at := Vector3((view.origin.x + cell.x + 0.5) * Grid.CELL, base + 0.065, (view.origin.y + cell.y + 0.5) * Grid.CELL)
		marks.append([Transform3D(Basis(Vector3.RIGHT * size, Vector3.FORWARD * size, Vector3.UP), at + Vector3.BACK * size * 0.5), Color(_roll(cell, 0, 17), _roll(cell, 0, 18), 0, 0)])
	Shaders.fill(ash, marks, MAX_CHAR)
	drawn.smoke = _boxes(level, heat, burnt)
	Shaders.fill(smoke, drawn.smoke, MAX_SMOKE)
	_light(level, heat, base)


## Uma chama dentro da célula: nem a largura nem o balanço passam da borda dela, e do lado de uma parede ficam aquém da face.
func _tongue(cell: Vector2i, i: int, base: float, heat: float) -> Array:
	var wide := lerpf(0.3, 0.52, heat) * (0.8 + 0.2 * _roll(cell, i, 4))
	var tall := minf(lerpf(0.4, 1.25, heat) * (0.7 + 0.5 * _roll(cell, i, 5)), view.wall_height() * 0.9)
	var half := wide * 0.5 + SWAY * wide / 0.52
	var at := Vector2(0.5, 0.5)
	for axis in 2:
		var lo := -(0.5 - _wall_of(cell, 1 if axis == 0 else 3) - half)
		var hi := 0.5 - _wall_of(cell, 0 if axis == 0 else 2) - half
		at[axis] += lerpf(lo, hi, _roll(cell, i, 6 + axis)) if lo < hi else (lo + hi) * 0.5
	var spot := Vector3((view.origin.x + cell.x + at.x) * Grid.CELL, base + 0.05, (view.origin.y + cell.y + at.y) * Grid.CELL)
	return [Transform3D(Basis.from_scale(Vector3(wide, tall, 1.0)), spot), Color(_roll(cell, i, 8), _roll(cell, i, 9), 0, 0)]


## A parede do lado `dir` (de DIRS) ocupa quanto da célula: a de fora fica toda por dentro, a de dentro parte ao meio.
func _wall_of(cell: Vector2i, dir: int) -> float:
	var open: Dictionary = _open.get(view.current_floor, {})
	if int(open.get(cell, 0)) & (1 << dir):
		return 0.0
	return WallPanels.THICKNESS * (0.5 if open.has(cell + DIRS[dir]) else 1.0)


## A fumaça do andar: cada cômodo do motor em retângulos cheios (a caixa não passa da parede), um lote só.
func _boxes(level: int, heat: float, burnt: float) -> Array:
	var out: Array = []
	var from: int = _order[0].z if not _order.is_empty() else 0
	var tall: float = view.wall_height() - 0.02
	var base := level * Grid.floor_height() + 0.01
	for room: Array in rooms(level):
		var near := 1 << 20
		var glow := 0.0
		for cell: Vector2i in room:
			near = mini(near, int(_steps.get(Vector3i(cell.x, cell.y, level), 1 << 20)))
			glow = maxf(glow, 1.0 if cell in burning else 0.0)
		var fill := fill_of(heat, burnt, near, level - from)
		if fill < 0.03:
			continue
		for rect: Rect2i in blocks(room):
			var size := Vector3(rect.size.x * Grid.CELL, tall, rect.size.y * Grid.CELL)
			var at := Vector3((view.origin.x + rect.position.x) * Grid.CELL, base, (view.origin.y + rect.position.y) * Grid.CELL) + size * 0.5
			out.append([Transform3D(Basis.from_scale(size), at), Color(fill, glow * heat * 0.7, _roll(rect.position, 0, 10), 0)])
	return out


## Os cômodos do andar pela própria planta: células ligadas sem passar por porta nem parede; sem cômodos do motor, o andar inteiro.
func rooms(level: int) -> Array:
	var out: Array = []
	var open: Dictionary = _open.get(level, {})
	var taken := {}
	for cells: Array in view.rooms_by_level.get(level, []):
		var mine := cells.filter(func(cell): return open.has(cell) and not taken.has(cell))
		for cell in mine:
			taken[cell] = true
		if not mine.is_empty():
			out.append(mine)
	var rest := open.keys().filter(func(cell): return not taken.has(cell))
	if not rest.is_empty():
		out.append(rest)
	return out


## Um conjunto de células em poucos retângulos cheios, sem sobrepor.
static func blocks(cells: Array) -> Array[Rect2i]:
	var out: Array[Rect2i] = []
	var left := {}
	for cell in cells:
		left[cell] = true
	var sorted := cells.duplicate()
	sorted.sort_custom(func(a, b): return a.y < b.y if a.y != b.y else a.x < b.x)
	for cell: Vector2i in sorted:
		if not left.has(cell):
			continue
		var size := Vector2i(1, 1)
		while left.has(cell + Vector2i(size.x, 0)):
			size.x += 1
		while range(size.x).all(func(x): return left.has(cell + Vector2i(x, size.y))):
			size.y += 1
		for y in size.y:
			for x in size.x:
				left.erase(cell + Vector2i(x, y))
		out.append(Rect2i(cell, size))
	return out


## A luz fica sobre a célula em chamas mais perto do meio do fogo: nunca dentro de uma parede.
func _light(level: int, heat: float, base: float) -> void:
	light.visible = not burning.is_empty()
	if burning.is_empty():
		return
	var middle := Vector2.ZERO
	for cell: Vector2i in burning:
		middle += Vector2(cell) / burning.size()
	var best: Vector2i = burning[0]
	for cell: Vector2i in burning:
		if Vector2(cell).distance_squared_to(middle) < Vector2(best).distance_squared_to(middle):
			best = cell
	light.position = Vector3((view.origin.x + best.x + 0.5) * Grid.CELL, base + view.wall_height() * 0.55, (view.origin.y + best.y + 0.5) * Grid.CELL)
	light.omni_range = lerpf(3.5, 9.0, heat)
	light.set_meta("energy", lerpf(1.2, 4.0, heat))
