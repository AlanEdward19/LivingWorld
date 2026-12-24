extends "res://Scenes/cosmos/cosmos_layer.gd"
## #1181: as naves a caminho: o ponto com a chama do motor e o trajeto. A camada nasce quando a primeira aparece e morre com a última: sem
## viagem não há nó nem conta. Onde cada uma está sai de `cosmos_voyage.gd`; de quem só se vê a luz, só a direção.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const Bodies := preload("res://Scenes/cosmos/cosmos_bodies.gd")
const Voyage := preload("res://Scenes/cosmos/cosmos_voyage.gd")
const CRAFT := preload("res://shaders/cosmos/craft.gdshader")
const PATH := preload("res://shaders/cosmos/craft_path.gdshader")
const STEPS := 192
const FIRST_M := 2.0e7 ## onde o trajeto começa a ser contado: junto do planeta
const BY_EYE := 0.44 ## a que distância do mundo se desenha a luz de que só se sabe a direção (alturas da vista)
const SIZE := 0.055 ## a chama, em alturas da vista
const RING_S := 2.2 ## quanto dura o anel de algo que acaba de acontecer
const MARKS := 6
const LEAST_PX := 8.0 ## chama menor que isto não se vê: o nome dela seria um nome no vazio
const TRAIL := 0.10 ## o trajeto de quem ninguém escolheu: só isto em volta da nave (alturas da vista)
const FAINT := 0.45
const KNOWN := Vector3(0.45, 0.78, 1.0)
const ADRIFT := Vector3(1.0, 0.42, 0.30)

var seen := {} ## nave -> {at, px, depth, show}
var chosen := "" ## a que está sob o cursor
var picked := "" ## a que se segue, ou a da ficha
var calm := false ## Opções: sem clarão
var _nodes := {} ## nave -> {craft, path, ring, moments, status}
var _home := {}
var _line: ArrayMesh


func _drop(id: String) -> void:
	for node in [_nodes[id].craft, _nodes[id].path]:
		parts.erase(node)
		node.queue_free()
	_nodes.erase(id)


func _make(c: Dictionary) -> Dictionary:
	if _line == null:
		var points := PackedVector3Array()
		for i in STEPS + 1:
			points.append(Vector3(float(i) / STEPS, 0.0, 0.0))
		_line = ribbon([{"points": points, "color": Color.WHITE, "tag": 0.0}])
	return {"craft": part(quad(), CRAFT, 4), "path": part(_line, PATH, 2), "ring": 0.0, "moments": c.moments.size(), "status": c.status, "whole": 1.0 if _wanted(c.id) else 0.0, "told": null, "screen": Vector2.ZERO}


## Só o trajeto da escolhida e o da apontada aparecem inteiros: o de todas são riscos por cima do céu.
func _wanted(id: String) -> bool:
	return id == chosen or id == picked


## A fração do trajeto (a do shader) de quem está a `gone` metros.
static func share(gone: float, whole: float) -> float:
	return clampf(log(maxf(gone, FIRST_M) / FIRST_M) / maxf(log(whole / FIRST_M), 1e-6), 0.0, 1.0)


## Onde a nave é desenhada (m, como `positions`): a de que só se vê a luz fica no rumo dela, à mesma distância na tela em toda escala.
static func spot(c: Dictionary, model, now_ms: float, u: float) -> PackedFloat64Array:
	var gone: float = model.scale.height(u) * BY_EYE if not c.measured else Voyage.left_at(c, now_ms) * M.LIGHT_YEAR
	if not c.measured and model.system_id == model.data.universe.system:
		return M.add(model.positions[model.data.universe.body], M.from3(c.way, gone))
	return model.off_home(c.way, gone, now_ms, u)


func update(crafts: Array, model, camera, bodies, screen: Vector2, now_ms: float, clock: float, delta: float) -> void:
	seen.clear()
	for id in _nodes.keys():
		if not crafts.any(func(c: Dictionary) -> bool: return c.id == id):
			_drop(id)
	var u: float = camera.level
	var show := smoothstep(0.5, 0.8, u) * (1.0 - smoothstep(3.0, 3.3, u)) if model.at_home() else 0.0
	if show > 0.003:
		_frame(model, camera, now_ms, u)
	for c in crafts:
		if not _nodes.has(c.id):
			_nodes[c.id] = _make(c)
		var mine: Dictionary = _nodes[c.id]
		if c.moments.size() > mine.moments or c.status != mine.status: # aconteceu com a vista aberta
			mine.ring = 1.0
		mine.moments = c.moments.size()
		mine.status = c.status
		mine.ring = maxf(mine.ring - delta / RING_S, 0.0)
		mine.whole = move_toward(mine.whole, 1.0 if _wanted(c.id) else 0.0, delta * 4.0)
		_draw(c, mine, show if c.measured else show * (1.0 - smoothstep(2.0, 2.2, u)), model, camera, bodies, screen, now_ms, clock)


func _draw(c: Dictionary, mine: Dictionary, show: float, model, camera, bodies, screen: Vector2, now_ms: float, clock: float) -> void:
	var u: float = camera.level
	var at: Vector3 = camera.seen(spot(c, model, now_ms, u))
	var tint := ADRIFT if c.status == "adrift" else KNOWN
	if appear(mine.craft, show):
		var push := Voyage.engine(c, now_ms)
		mine.craft.position = at
		put(mine.craft, {"aim": -c.way * (float(push) if push != 0 else 1.0), "engine": absf(push), "span": SIZE * camera.height * camera.unit * (1.35 if chosen == c.id else 1.0),
			"bright": 1.0 if c.known else clampf((8.0 - c.magnitude) / 6.0, 0.35, 1.3), "ring": 0.0 if calm else mine.ring, "clock": 0.0 if calm else clock, "tint": tint})
		if (at * camera.basis).z < 0.0:
			var far: float = at.length() / camera.unit
			var drawn: float = SIZE * camera.height * screen.y * 0.5 / tan(deg_to_rad(camera.fov) * 0.5) / far # a chama na tela, em pontos: de muito longe não sobra nada dela
			seen[c.id] = {"at": Bodies._project(at, camera.basis, camera.fov, screen), "px": SIZE * screen.y * 0.22, "depth": far, "drawn": drawn,
				"show": 0.0 if bodies.hides(at.normalized(), far) else show * smoothstep(LEAST_PX * 0.5, LEAST_PX, drawn)} # atrás de um corpo, ou sem brilho que se veja: sem nome e sem clique
	if show <= 0.003 or not c.measured:
		mine.path.visible = false
		return
	var apart: float = (at - _home.home_at).length() / (camera.height * camera.unit)
	var short: float = FAINT * smoothstep(1.2, 1.6, u) * smoothstep(0.04, 0.14, apart) # perto do planeta, nenhum
	if not appear(mine.path, show * lerpf(short, 1.0, mine.whole)):
		return
	var whole: float = maxf(c.total * M.LIGHT_YEAR, FIRST_M * 2.0)
	if not is_same(mine.told, c) or mine.screen != screen: # o que só muda quando o servidor fala de novo
		mine.told = c
		mine.screen = screen
		var marks := PackedFloat32Array()
		for m in c.moments.slice(-MARKS):
			marks.append(share(Voyage.left_at(c, m.at_ms) * M.LIGHT_YEAR, whole) if m.kind != "departed" else -1.0)
		while marks.size() < MARKS:
			marks.append(-1.0)
		put(mine.path, {"way": c.way, "marks": marks, "screen": screen, "tint": tint})
	put(mine.path, _home)
	put(mine.path, {"whole": whole / model.a_ref, "here": share(maxf(Voyage.left_at(c, now_ms), 0.0) * M.LIGHT_YEAR, whole), "ship": at, "trail": lerpf(TRAIL, 4.0, mine.whole * mine.whole)})


## O que todos os trajetos dividem neste quadro.
func _frame(model, camera, now_ms: float, u: float) -> void:
	var home: Dictionary = model.data.systems[model.data.universe.system].bodies[model.data.universe.body]
	var k: float = Model.squeeze_at(u) * (1.0 - smoothstep(2.05, 2.45, u)) if model.system_id == model.data.universe.system else 0.0
	_home = {"star_at": camera.seen(M.mul(model.home_offset, -1.0)), "home_at": camera.seen(model.off_home(Vector3.UP, 0.0, now_ms, u)), "home_real": M.to3(M.orbit_position(home, now_ms), 1.0 / model.a_ref),
		"first": FIRST_M / model.a_ref, "reference": model.a_ref * camera.unit, "squeeze": lerpf(1.0, Model.SQUEEZE, k)}
