extends "res://Scenes/cosmos/cosmos_layer.gd"
## #689: a escala do sistema: órbitas (um desenho), cinturões (um MultiMesh cada, sem dado por pedra) e a cauda do cometa.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const Bodies := preload("res://Scenes/cosmos/cosmos_bodies.gd")
const ORBIT := preload("res://shaders/cosmos/orbit.gdshader")
const ROCKS := preload("res://shaders/cosmos/rocks.gdshader")
const TAIL := preload("res://shaders/cosmos/tail.gdshader")

const STEPS := 160 ## pontos por órbita
const MAX_ORBITS := 64
const MAX_ROCKS := 2600 ## por cinturão: o motor diz quantos são; a tela mostra esta amostra
const MAX_BELTS := 4

var chosen := "" ## corpo sob o cursor
var _built := ""
var _reference := 0.0
var _orbits: GeometryInstance3D
var _belts: Array = [] ## [{node, belt}]
var _tails := {} ## cometa -> nó
var _slot := {} ## corpo -> número na fita


func _build(model, t_ms: float) -> void:
	for node in parts:
		node.queue_free()
	parts.clear()
	_belts.clear()
	_tails.clear()
	_slot.clear()
	_built = model.system_id
	_reference = model.a_ref
	var lines: Array = []
	for id in model.system.order:
		var b: Dictionary = model.body(id)
		if b.parent != model.system.star or b.a <= 0.0 or lines.size() >= MAX_ORBITS:
			continue
		var points := PackedVector3Array()
		var now := M.elements(b, t_ms)
		for i in STEPS + 1:
			points.append(M.to3(M.point_at(now, TAU * i / STEPS), 1.0 / model.a_ref))
		var base: Color = b.colors[0] if not b.colors.is_empty() else Color(0.35, 0.5, 0.8)
		var top := maxf(maxf(base.r, base.g), maxf(base.b, 0.05))
		_slot[id] = lines.size()
		lines.append({"points": points, "color": (base * (1.0 / top)).lerp(Color(0.30, 0.52, 1.0), 0.45) * 0.42, "tag": float(lines.size())})
		if b.kind == "comet":
			_tails[id] = part(quad(), TAIL, 3)
	_orbits = part(ribbon(lines), ORBIT, 1)
	for belt in model.system.belts.slice(0, MAX_BELTS):
		var stone := SphereMesh.new()
		stone.radius = 1.0
		stone.height = 2.0
		stone.radial_segments = 6
		stone.rings = 2
		var node := part(crowd(stone, mini(belt.count, MAX_ROCKS)), ROCKS, 0)
		var one: Color = belt.colors[0] if belt.colors.size() > 0 else Color(0.28, 0.24, 0.20)
		var two: Color = belt.colors[1] if belt.colors.size() > 1 else one * 0.5
		put(node, {"seed": int(belt.seed) % 100000, "thickness": belt.thickness, "color_a": Vector3(one.r, one.g, one.b), "color_b": Vector3(two.r, two.g, two.b)})
		_belts.append({"node": node, "belt": belt})


func update(model, camera, screen: Vector2, t_ms: float, clock: float) -> void:
	var u: float = camera.level
	var lines := smoothstep(1.32, 1.72, u) * (1.0 - smoothstep(2.12, 2.32, u))
	if not model.at_home() or lines <= 0.003:
		for node in parts:
			node.visible = false
		return
	if _built != model.system_id or _reference != model.a_ref:
		_build(model, t_ms)
	var star_at: Vector3 = camera.seen(PackedFloat64Array([0.0, 0.0, 0.0]))
	var power := lerpf(1.0, Model.SQUEEZE, Model.squeeze_at(u))
	var common := {"star_at": star_at, "reference": model.a_ref * camera.unit, "squeeze": power}
	if appear(_orbits, lines):
		var phase := PackedFloat32Array()
		phase.resize(MAX_ORBITS)
		for id in _slot:
			var b: Dictionary = model.body(id)
			var x := M.eccentric_anomaly(M.elements(b, t_ms).mean, b.e)
			phase[_slot[id]] = fposmod(x / TAU, 1.0)
		put(_orbits, common)
		put(_orbits, {"screen": screen, "phase": phase, "chosen": float(_slot.get(chosen, -1))})
	var px := 2.0 * tan(deg_to_rad(camera.fov) * 0.5) / screen.y
	var year := 0.0 # Kepler: T² ∝ a³, pela primeira órbita do sistema
	for id in _slot:
		year = model.body(id).period_ms / pow(model.body(id).a, 1.5)
		break
	for item in _belts:
		var belt: Dictionary = item.belt
		if appear(item.node, lines):
			var middle: float = 0.5 * (belt.inner + belt.outer)
			put(item.node, common)
			put(item.node, {"span": Vector2(belt.inner, belt.outer) / model.a_ref, "unit_px": px, "turn": fmod(t_ms / (year * pow(middle, 1.5)), 4096.0) if year > 0.0 else 0.0})
	for id in _tails:
		var at: PackedFloat64Array = model.positions[id]
		var b: Dictionary = model.body(id)
		var real := M.length(M.orbit_position(b, t_ms))
		var glow := clampf(2.2 * M.AU / maxf(real, 1.0), 0.0, 1.25)
		var node: GeometryInstance3D = _tails[id]
		if appear(node, lines * smoothstep(0.03, 0.12, glow)):
			node.position = camera.seen(at)
			var away := M.to3(at, 1.0 / maxf(M.length(at), 1.0))
			var ahead := M.add(M.orbit_position(b, t_ms + b.period_ms * 1e-4), M.orbit_position(b, t_ms), -1.0)
			put(node, {"away": away, "behind": -M.to3(ahead, 1.0 / maxf(M.length(ahead), 1.0)), "span": (0.05 + 0.24 * glow) * camera.height * camera.unit, "strength": 0.35 + glow,
				"clock": clock, "least": px * node.position.length() * 2.0})
