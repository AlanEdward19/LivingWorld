extends Node3D
## #1371: a linha da escola: trilho, as duas plataformas e o trem, que está onde o relógio do mundo diz (a mesma conta de `StudyTrains`, no motor). Só se vê com a escola
## em cena: para quem não tem magia o motor não a manda, e a plataforma também não aparece. Trilho que corta a serra só se desenha nas pontas, com boca de túnel.

const Places := preload("res://Scenes/render/arcane_places.gd")
const Forms := preload("res://Scenes/render/arcane_forms.gd")
const Look := preload("res://Scenes/render/arcane_look.gd")
const Water := preload("res://Scenes/render/arcane_water.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const Grid := preload("res://Scenes/grid.gd")

const CAR_M := 9.0
const CARS := 3 ## vagões atrás da máquina
const TUNNEL := 14 ## células de trilho à vista em cada ponta, na serra

var line: Dictionary
var clock_ms: Callable ## () -> float: o relógio do mundo
var school_here: Callable ## () -> bool
var ground_at: Callable
var train := Node3D.new()
var _hills := -1.0 ## o relevo com que a linha foi assentada
var _from: Vector3
var _to: Vector3
var _a: Vector3
var _b: Vector3
var _tunnel := false
var _look_in := 0.0
var _task := -1 ## o desenho em curso
var _made: Dictionary = {} ## peça -> malhas


## As linhas que o mundo traz (`Presentation.rails`).
static func lines(raw: Variant) -> Array:
	var block: Variant = raw.get("presentation", raw) if raw is Dictionary else null
	var list: Variant = block.get("rails") if block is Dictionary else null
	return (list if list is Array else []).filter(func(l: Variant) -> bool:
		return l is Dictionary and ["from", "to", "start", "end"].all(func(k: String) -> bool: return l.get(k) is Array and l[k].size() == 2))


func setup(raw: Dictionary) -> void:
	line = raw
	name = "ArcaneRails"
	_from = _spot(raw.from)
	_to = _spot(raw.to)
	_a = _spot(raw.start)
	_b = _spot(raw.end)
	_tunnel = absf(_a.x - _b.x) > 0.5 and absf(_a.z - _b.z) > 0.5
	visible = false


## As peças não dependem do chão: desenham-se uma vez, fora da linha principal, e só quando a escola entra em cena.
func _draw_pieces() -> void:
	var long := _a.distance_to(_b) if not _tunnel else float(TUNNEL)
	_task = WorkerThreadPool.add_task(func() -> void: _made = {"track": _track(long, _tunnel), "hidden": _platform(true), "open": _platform(false), "engine": _engine(), "car": _car()}, false, "linha arcana")


## Espera o desenho e assenta a linha.
func finish() -> void:
	WorkerThreadPool.wait_for_task_completion(_task)
	_task = -1
	for piece: String in _made:
		_made[piece] = _made[piece]._made()
	_build()


func _exit_tree() -> void:
	if _task >= 0:
		WorkerThreadPool.wait_for_task_completion(_task)
		_task = -1
		_made = {}


## Assenta a linha no chão que se conhece agora; o relevo da serra pode chegar depois, e aí ela se refaz.
func _build() -> void:
	_hills = Grid.hill_top
	if train.get_parent() == self:
		remove_child(train)
	for piece in get_children():
		piece.free()
	_a.y = _ground(_a)
	_b.y = _ground(_b)
	var way := (_b - _a).normalized()
	var ends := [[_a, way], [_b, -way]] if _tunnel else [[_a, way]]
	for end: Array in ends:
		_place(_made.track, Transform3D(_facing(end[1]), end[0]), 160.0)
	for stop: Array in [[_from, str(line.get("platform", "")), true], [_to, str(line.get("name", "")), false]]:
		var at: Vector3 = stop[0]
		var on := _a + way * (at - _a).dot(way) # o ponto do trilho em frente à parada
		var side := (at - on)
		side = way.cross(Vector3.UP) if side.length() < 0.2 else side.normalized()
		var here := Transform3D(Basis(way if side.cross(way).y > 0.0 else -way, Vector3.UP, side).orthonormalized(), Vector3(on.x, _ground(on), on.z))
		_place(_made.hidden if stop[2] else _made.open, here * Transform3D(Basis.from_scale(Vector3.ONE / Grid.cell_meters)), 120.0)
		_name(here, stop[1])
	add_child(train)
	if train.get_child_count() > 0: # a serra chegou: só o chão muda, o trem é o mesmo
		return
	train.name = "Train"
	_place(_made.engine, Transform3D(Basis.from_scale(Vector3.ONE / Grid.cell_meters), _units(Vector3(0, 0, CAR_M * (CARS + 1) / 2.0))), 160.0, train)
	for i in CARS:
		_place(_made.car, Transform3D(Basis.from_scale(Vector3.ONE / Grid.cell_meters), _units(Vector3(0, 0, CAR_M * ((CARS - 1) / 2.0 - i)))), 160.0, train)
	train.add_child(_smoke())


static func _spot(cell: Array) -> Vector3:
	return Grid.flat(Vector2i(int(cell[0]), int(cell[1])))


static func _units(m: Vector3) -> Vector3:
	return m / Grid.cell_meters


static func _facing(way: Vector3) -> Basis:
	return Basis.looking_at(-way, Vector3.UP).scaled(Vector3.ONE / Grid.cell_meters) # +Z ao longo do trilho


func _ground(at: Vector3) -> float:
	var y: float = ground_at.call(at) if ground_at.is_valid() else 0.0
	return 0.0 if is_nan(y) else y # NAN = o plano (`world_view.ground_at`)


## Quanto da viagem já foi (0 na plataforma, 1 na escola) a esta hora do mundo, e se vai para a escola. A mesma conta de `StudyTrains`: meio ciclo a ida, meio a volta.
static func where(raw: Dictionary, ms: float) -> Vector2:
	var cycle := float(raw.get("everyMinutes", 3)) * 60000.0
	var ride := float(raw.get("rideSeconds", 18)) * 1000.0
	var t := fposmod(ms, cycle)
	var out := t < cycle / 2.0
	var left := (t if out else t - cycle / 2.0) - (cycle / 2.0 - ride)
	var done := clampf(left / ride, 0.0, 1.0)
	return Vector2(done if out else 1.0 - done, 1.0 if out else -1.0)


func _process(delta: float) -> void:
	_look_in -= delta
	if _look_in <= 0.0:
		_look_in = 0.5
		var here := school_here.is_valid() and bool(school_here.call())
		if here and _made.is_empty() and _task < 0:
			_draw_pieces()
		if _task >= 0 and WorkerThreadPool.is_task_completed(_task):
			finish()
		elif _task < 0 and not _made.is_empty() and _hills != Grid.hill_top:
			_build()
		visible = here and _task < 0
	if not visible or not clock_ms.is_valid():
		return
	move(float(clock_ms.call()))


## Põe o trem onde ele está nesta hora do mundo.
func move(ms: float) -> void:
	var at := where(line, ms)
	var here := _from.lerp(_to, at.x)
	var way := (_b - _a).normalized()
	var on := _a + way * (here - _a).dot(way)
	on.y = lerpf(_a.y, _b.y, at.x)
	var heading := way if at.y > 0.0 else -way
	train.position = on
	train.basis = Basis.looking_at(-heading, Vector3.UP)
	train.visible = not _tunnel or minf(on.distance_to(_a), on.distance_to(_b)) < TUNNEL


func _place(made: Dictionary, at: Transform3D, seen: float, into: Node3D = self) -> void:
	for part: String in ["body", "glow"]:
		if (made[part] as ArrayMesh).get_surface_count() == 0:
			continue
		var piece := MeshInstance3D.new()
		piece.mesh = made[part]
		piece.material_override = Merge.body_material() if part == "body" else Look.glass()
		piece.transform = at
		piece.visibility_range_end = seen
		piece.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if part == "body" else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		into.add_child(piece)


## O nome nas duas faces da tabuleta: lê quem espera e quem chega no trem.
func _name(at: Transform3D, text: String) -> void:
	for face: float in [-1.0, 1.0]:
		var label := Label3D.new()
		label.text = text
		label.font_size = 96
		label.pixel_size = minf(0.45 / 96.0, 6.4 / (52.0 * maxi(1, text.length()))) / Grid.cell_meters
		label.modulate = Color("fff2d0")
		label.outline_modulate = Color("23170f")
		label.outline_size = 14
		label.double_sided = false
		label.visibility_range_end = 40.0
		label.transform = at * Transform3D(Basis(Vector3.UP, 0.0 if face > 0.0 else PI), _units(Vector3(0, 3.62, 3.2 + face * 0.08)))
		add_child(label)


# --- as peças, em metros ------------------------------------------------------------------------------------------------------------------

static func _maker(word: int):
	var made := Places.new()
	made._begin(word)
	return made


## Trilho ao longo de +Z, a partir da origem.
static func _track(units: float, tunnel: bool) -> Places:
	var made = _maker(3)
	var long := units * Grid.cell_meters
	var iron := Forms.kind(Color("5a5f63"), Detail.METAL)
	var wood := Forms.kind(Color("4b382a"), Detail.PLANKS)
	made.box(Transform3D(Basis(), Vector3(0, 0.04, long / 2)), Vector3(3.0, 0.16, long + 2.0), Forms.kind(Color("7d766b"), Detail.ROCK))
	for i in int(long / 1.1):
		made.box(Transform3D(Basis(), Vector3(0, 0.16, 0.5 + i * 1.1)), Vector3(2.4, 0.12, 0.34), wood)
	for s: float in [-0.72, 0.72]:
		made.box(Transform3D(Basis(), Vector3(s, 0.28, long / 2)), Vector3(0.1, 0.16, long + 1.0), iron)
	if tunnel: # a boca de pedra em que ele some
		for i in 9:
			var a := PI * (i + 0.5) / 9
			made.box(Transform3D(Basis(Vector3.BACK, a + PI / 2), Vector3(cos(a) * 3.1, 1.2 + sin(a) * 3.3, long)), Vector3(1.2, 1.0, 2.0), made.stone if i % 2 == 0 else made.lime)
		for s: float in [-1.0, 1.0]:
			made.box(Transform3D(Basis(), Vector3(s * 3.1, 0.8, long)), Vector3(1.0, 2.2, 2.0), made.stone)
		made.box(Transform3D(Basis(), Vector3(0, 2.0, long + 0.6)), Vector3(5.4, 4.4, 0.4), Color("0c0e10"))
	return made


## A plataforma, com o trilho em x (o meio dela em frente à origem) e as pessoas do lado +Z. `hidden` = a da cidade: entra-se por um arco com cartaz rasgado.
static func _platform(hidden: bool) -> Places:
	var made = _maker(11 if hidden else 12)
	var iron := Forms.kind(Color("2f3d3a"), Detail.METAL)
	var long := 24.0
	for s: float in [-1.0, 1.0]: # calçamento baixo: quem anda sobe sem degrau
		made.box(Transform3D(Basis(), Vector3(s * long / 4, 0.05, 3.4)), Vector3(long / 2, 0.12, 3.4), made.stone if s < 0 else made.stone.lightened(0.03))
	made.box(Transform3D(Basis(), Vector3(0, 0.1, 1.85)), Vector3(long, 0.1, 0.3), Color("d9b04a"))
	for i in 5:
		var x := -long / 2 + 1.5 + i * (long - 3.0) / 4
		if i == 2:
			continue
		made.box(Transform3D(Basis(), Vector3(x, 2.0, 4.6)), Vector3(0.2, 4.0, 0.2), iron)
		made.box(Transform3D(Basis(Vector3.RIGHT, 0.7), Vector3(x, 3.6, 3.9)), Vector3(0.12, 0.12, 1.8), iron)
		made.lamp(Vector3(x, 3.1, 3.4), 0.6)
	for part: Array in [[1.6, 4.3, 3.3, 4.7], [3.3, 4.7, 5.2, 4.25]]: # a marquise de duas águas
		made.quad(Vector3(-long / 2, part[1], part[0]), Vector3(long / 2, part[1], part[0]), Vector3(long / 2, part[3], part[2]), Vector3(-long / 2, part[3], part[2]), Vector3.UP, made.slate)
		made.quad(Vector3(-long / 2, part[1] - 0.06, part[0]), Vector3(long / 2, part[1] - 0.06, part[0]), Vector3(long / 2, part[3] - 0.06, part[2]), Vector3(-long / 2, part[3] - 0.06, part[2]), Vector3.DOWN, made.slate.darkened(0.4))
	made.box(Transform3D(Basis(), Vector3(0, 3.62, 3.2)), Vector3(7.0, 0.8, 0.12), Color("3b2a20")) # a tabuleta do nome
	for x: float in [-7.0, 7.0]: # bancos e baús
		made.box(Transform3D(Basis(), Vector3(x, 0.5, 4.4)), Vector3(2.2, 0.1, 0.5), Forms.kind(Color("6a4526"), Detail.PLANKS))
		made.box(Transform3D(Basis(), Vector3(x, 0.8, 4.68)), Vector3(2.2, 0.5, 0.08), Forms.kind(Color("6a4526"), Detail.PLANKS))
		for k: float in [-0.9, 0.9]:
			made.box(Transform3D(Basis(), Vector3(x + k, 0.28, 4.45)), Vector3(0.1, 0.44, 0.5), iron)
	for i in 4:
		made.box(Transform3D(Basis(Vector3.UP, i * 0.4), Vector3(9.4 + (i % 2) * 1.0, 0.36 + int(i / 2.0) * 0.5, 4.2)), Vector3(0.9, 0.48, 0.55), Forms.kind([Color("6e4a2a"), Color("3f4a3a"), Color("5a2a26"), Color("2d3b57")][i], Detail.PLANKS))
	if hidden: # o muro com o arco do cartaz: do lado de fora ninguém vê a rua dos trilhos
		var brick := Forms.kind(Color("7c4c3c"), Detail.STONE)
		for s: float in [-1.0, 1.0]:
			made.box(Transform3D(Basis(), Vector3(s * 6.6, 1.9, 5.4)), Vector3(10.6, 3.8, 0.4), brick)
			made.box(Transform3D(Basis(), Vector3(s * 1.4, 1.6, 5.4)), Vector3(0.4, 3.2, 0.7), made.lime)
			made.box(Transform3D(Basis(Vector3.BACK, s * 0.12), Vector3(s * 0.95, 1.9, 5.45)), Vector3(0.5, 2.2, 0.03), Forms.kind(Color("d8c79a"), Detail.FABRIC)) # as duas tiras do cartaz
		for i in 7:
			var a := PI * (i + 0.5) / 7
			made.box(Transform3D(Basis(Vector3.BACK, a + PI / 2), Vector3(cos(a) * 1.4, 3.1 + sin(a) * 1.1, 5.4)), Vector3(0.75, 0.45, 0.7), made.lime)
	return made


static func _wheels(made, count: int, radius: float, iron: Color) -> void:
	for k in count:
		for s: float in [-1.0, 1.0]:
			made.lathe(Transform3D(Basis(Vector3.BACK, PI / 2), Vector3(s * 0.8, 0.36 + radius, -CAR_M / 2 + 1.4 + k * (CAR_M - 2.8) / maxi(1, count - 1))), [Vector2(0, -0.08), Vector2(radius, -0.08), Vector2(radius, 0.08), Vector2(0, 0.08)], [iron], 12)


## O vagão: azul de noite, friso de metal, janelas acesas e portas de correr.
static func _car() -> Places:
	var made = _maker(21)
	var iron := Forms.kind(Color("23292b"), Detail.METAL)
	var coat := Forms.kind(Color("24486b"), Detail.METAL)
	made.box(Transform3D(Basis(), Vector3(0, 0.86, 0)), Vector3(2.3, 0.24, CAR_M - 0.4), iron)
	made.box(Transform3D(Basis(), Vector3(0, 2.05, 0)), Vector3(2.5, 2.2, CAR_M - 0.5), coat)
	made.lathe(Transform3D(Basis(Vector3.RIGHT, PI / 2) * Basis.from_scale(Vector3(1, 1, 0.5)), Vector3(0, 3.1, -CAR_M / 2 + 0.2)), [Vector2(0, 0), Vector2(1.34, 0), Vector2(1.34, CAR_M - 0.4), Vector2(0, CAR_M - 0.4)], [iron], 14)
	for s: float in [-1.0, 1.0]:
		made.box(Transform3D(Basis(), Vector3(s * 1.27, 1.5, 0)), Vector3(0.05, 0.1, CAR_M - 0.5), made.metal)
		made.box(Transform3D(Basis(), Vector3(s * 1.27, 2.95, 0)), Vector3(0.05, 0.1, CAR_M - 0.5), made.metal)
		for k in 5:
			var side := Transform3D(Basis(Vector3.UP, s * PI / 2), Vector3(s * 1.26, 1.72, -CAR_M / 2 + 1.5 + k * 1.5))
			if k == 2:
				made.box(side * Transform3D(Basis(), Vector3(0, 0.05, 0.02)), Vector3(0.95, 1.9, 0.05), coat.lightened(0.14))
			made.panes(side * Transform3D(Basis(), Vector3(0, 0.05, 0.03)), 0.85, 1.0, made.metal, 1, 2)
	_wheels(made, 4, 0.36, iron)
	made.box(Transform3D(Basis(), Vector3(0, 0.75, CAR_M / 2 - 0.1)), Vector3(0.3, 0.2, 0.7), iron)
	return made


## A máquina: caldeira comprida, chaminé em sino, cabine e o farol na frente (+Z).
static func _engine() -> Places:
	var made = _maker(22)
	var iron := Forms.kind(Color("23292b"), Detail.METAL)
	var coat := Forms.kind(Color("1f3a56"), Detail.METAL)
	var long := Basis(Vector3.RIGHT, PI / 2)
	made.box(Transform3D(Basis(), Vector3(0, 0.95, 0)), Vector3(2.2, 0.3, CAR_M - 0.4), iron)
	made.lathe(Transform3D(long, Vector3(0, 2.05, -1.6)), [Vector2(0, 0), Vector2(1.0, 0), Vector2(1.0, 5.2), Vector2(0.86, 5.6), Vector2(0, 5.7)], [coat, coat, made.metal, iron], 18)
	for z: float in [-0.6, 1.0, 2.6]:
		made.lathe(Transform3D(long, Vector3(0, 2.05, z)), [Vector2(1.04, 0), Vector2(1.04, 0.14)], [made.metal], 18)
	made.lathe(Transform3D(Basis(), Vector3(0, 2.9, 2.9)), [Vector2(0.3, 0), Vector2(0.24, 0.7), Vector2(0.5, 1.25), Vector2(0.42, 1.32)], [iron, iron, made.metal], 12)
	made.lathe(Transform3D(Basis(), Vector3(0, 2.95, 0.9)), [Vector2(0.4, 0), Vector2(0.4, 0.25), Vector2(0.0, 0.6)], [made.metal], 12)
	made.box(Transform3D(Basis(), Vector3(0, 2.3, -2.9)), Vector3(2.5, 2.7, 2.4), coat)
	made.box(Transform3D(Basis(), Vector3(0, 3.75, -2.9)), Vector3(2.8, 0.16, 2.9), iron)
	for s: float in [-1.0, 1.0]:
		made.panes(Transform3D(Basis(Vector3.UP, s * PI / 2), Vector3(s * 1.26, 2.2, -2.9)), 1.2, 1.0, made.metal, 2, 1)
		made.box(Transform3D(Basis(), Vector3(s * 0.95, 0.75, 0.9)), Vector3(0.12, 0.14, 4.4), made.metal)
	for i in 5:
		made.box(Transform3D(Basis(Vector3.RIGHT, -0.5), Vector3(-0.8 + i * 0.4, 0.6, 4.4)), Vector3(0.12, 0.8, 0.12), made.metal)
	made.lantern(Vector3(0, 2.1, 4.35), 0.7, Color("ffe9b0"))
	_wheels(made, 4, 0.52, iron)
	return made


static func _smoke() -> GPUParticles3D:
	var puff := GPUParticles3D.new()
	puff.amount = 18
	puff.lifetime = 2.2
	puff.position = _units(Vector3(0, 4.3, CAR_M * (CARS + 1) / 2.0 + 2.9))
	puff.visibility_range_end = 70.0
	puff.visibility_aabb = AABB(Vector3(-6, -1, -6), Vector3(12, 8, 12))
	puff.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var way := ParticleProcessMaterial.new()
	way.direction = Vector3.UP
	way.spread = 14.0
	way.initial_velocity_min = 0.8
	way.initial_velocity_max = 1.4
	way.gravity = Vector3(0, 0.2, 0)
	way.scale_min = 0.5
	way.scale_max = 1.1
	var fade := Gradient.new()
	fade.colors = PackedColorArray([Color(1, 1, 1, 0.5), Color(1, 1, 1, 0)])
	var ramp := GradientTexture1D.new()
	ramp.gradient = fade
	way.color_ramp = ramp
	puff.process_material = way
	puff.draw_pass_1 = Water.puff_mesh()
	return puff
