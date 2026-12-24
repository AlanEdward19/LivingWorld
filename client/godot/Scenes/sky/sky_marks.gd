extends Node3D
## #904: o que fica depois da queda: a cova do tamanho que o motor diz e o objeto do mundo (`leavings`) com a forma, as medidas e o material do
## projeto dele. Nasce com a primeira marca e some com a última; parado não gasta quadro: só há processo enquanto alguma ainda fumega.

const S := preload("res://Scenes/sky/sky_math.gd")
const Grid := preload("res://Scenes/grid.gd")
const Kit := preload("res://Scenes/power/fx_kit.gd")
const CRATER := preload("res://shaders/sky/crater.gdshader")
const HULL := preload("res://shaders/sky/hull.gdshader")
const SMOKE := preload("res://shaders/sky/smoke.gdshader")
const RINGS := [0.0, 0.3, 0.6, 0.8, 0.90, 0.96, 1.02, 1.10, 1.22, 1.45, 1.8, 2.3, 3.1] ## em raios
const RIM := 0.16 ## a borda erguida, em raios
const AROUND := 56
const DEEP := 0.4 ## um quinto do diâmetro (Collins et al. 2005)
const HOT_H := 0.6 ## horas do mundo para a brasa cair a um terço
const SMOKES_H := 7.0
const WORN_DAYS := 500.0 ## chuva e mato alisam a cova
const LEAN := 0.22 ## rad: como ele parou, inclinado
const LIFT := 0.05 ## acima da rua e da trilha desenhadas (`ground_renderer.gd`: 0,018)
const SUNK := 0.18 ## quanto do casco fica abaixo do chão
const MIN_PART := 0.02
const FINEST := 8.0 ## na encosta: quantos vãos da malha cabem, no máximo, num raio da cova (senão, um por célula)

var host
var marks := {} ## id -> {node, crater, hull, smoke, at_ms, size, cell, design}
var clock := 0.0


func _init() -> void:
	name = "SkyMarks"
	set_process(false)


func _ready() -> void:
	set_process(_smoking()) # ao entrar na cena o Godot liga o processo de quem tem `_process`


## `wanted`: [{id, cell, at_ms, crater_m, dir, design_id (-1 = só a cova)}].
func show_marks(wanted: Array) -> void:
	var keep := {}
	for w in wanted:
		keep[w.id] = true
		if not marks.has(w.id) or marks[w.id].cell != w.cell or marks[w.id].wants != w.design_id:
			_drop(w.id)
			_make(w)
		elif w.design_id > 0 and marks[w.id].hull == null:
			_hull(marks[w.id], w)
	for id in marks.keys():
		if not keep.has(id):
			_drop(id)
	refresh()


func _drop(id: String) -> void:
	if marks.has(id):
		marks[id].node.queue_free()
		marks.erase(id)


func _make(w: Dictionary) -> void:
	var node := Node3D.new()
	add_child(node)
	node.position = host.ground(Grid.to_world(w.cell))
	var mark := {"node": node, "crater": null, "hull": null, "smoke": null, "at_ms": w.at_ms, "cell": w.cell, "wants": w.design_id, "dir": w.dir, "slope": Vector2.ZERO, "radius": Grid.units(w.crater_m) * 0.5}
	marks[w.id] = mark
	if w.crater_m > 0.0:
		var crater := _piece(node, _bowl(), CRATER)
		crater.position.y = LIFT
		crater.scale = Vector3.ONE * mark.radius
		var onward := Vector2(-w.dir.x, -w.dir.z)
		_put(crater, {"radius": mark.radius, "deep": DEEP, "onward": onward.normalized() if onward.length() > 0.01 else Vector2.ZERO})
		mark.crater = crater
		_drape(mark)
	if w.design_id > 0:
		_hull(mark, w)


## O chão mudou de altura: cada marca volta a pousar nele.
func reseat() -> void:
	for id in marks:
		var mark: Dictionary = marks[id]
		mark.node.position = host.ground(Grid.to_world(mark.cell))
		if mark.crater != null:
			_drape(mark)
		if mark.hull != null:
			_lay(mark)


## Na serra a malha da cova é a dela, com a altura do chão em cada ponto; no mundo plano todas dividem a mesma.
func _drape(mark: Dictionary) -> void:
	if not Grid.hilly():
		mark.crater.mesh = _bowl()
		mark.slope = Vector2.ZERO
	else:
		var at: Vector3 = mark.node.position
		var r: float = mark.radius * 0.9
		mark.crater.mesh = _bowl_on(at, mark.radius)
		mark.slope = Vector2(Grid.lift_at(at.x + r, at.z) - Grid.lift_at(at.x - r, at.z), Grid.lift_at(at.x, at.z + r) - Grid.lift_at(at.x, at.z - r)) / (2.0 * r)
	_put(mark.crater, {"slope": mark.slope})


## O casco deita na encosta em que parou.
func _lay(mark: Dictionary) -> void:
	var tilt := Grid.tilt_at(mark.node.position.x, mark.node.position.z)
	mark.hull.basis = Basis(Quaternion(Vector3.UP, Vector3(-tilt.x, 1.0, -tilt.z).normalized())) * Basis.from_euler(mark.turn)


func _piece(parent: Node3D, mesh: Mesh, shader: Shader) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	var material := ShaderMaterial.new()
	material.shader = shader
	material.set_shader_parameter("noise_tex", Kit.noise())
	node.material_override = material
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(node)
	return node


## O objeto, peça por peça, do projeto (`/designs/{id}`: tamanho em metros, x comprimento, y largura, z altura). Fica no fundo da cova, apontado para onde ia.
func _hull(mark: Dictionary, w: Dictionary) -> void:
	var body: Variant = host.design(w.design_id)
	if not body is Dictionary or body.get("parts", []).is_empty():
		return # vem depois; a próxima leitura tenta de novo
	var hull := Node3D.new()
	mark.node.add_child(hull)
	mark.hull = hull
	var looks := {}
	for m in body.get("materials", []):
		looks[int(m.get("id", 0))] = m
	var tall := 0.0
	var long := 0.0
	for p in body.parts:
		var mesh := shape(p)
		var box := mesh.get_aabb().size
		var piece := _piece(hull, mesh, HULL)
		piece.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
		piece.position = Vector3(Grid.units(float(p.offset[0])), Grid.units(float(p.offset[1])), Grid.units(float(p.offset[2])))
		if String(p.get("axis", "")) == "x":
			piece.rotation.z = PI / 2.0 # a malha nasce de pé; o projeto a deita ao comprido
			box = Vector3(box.y, box.x, box.z)
		tall = maxf(tall, piece.position.y + box.y * 0.5)
		long = maxf(long, box.x)
		var look: Dictionary = looks.get(int(p.material), {})
		_put(piece, {"color": Color(String(look.get("color", "#9a9ea6"))), "metal": clampf(float(look.get("conductivity", 0.6)) * 0.6, 0.0, 0.6)})
	var flat := Vector3(-w.dir.x, 0.0, -w.dir.z)
	mark.turn = Vector3(0.0, atan2(-flat.z, flat.x) if flat.length() > 0.01 else 0.4, -LEAN if long > 0.4 else 0.0) # a ponta enterrada na terra
	_lay(mark)
	hull.position.y = -tall * SUNK


## A malha de uma peça do projeto (`DesignPartView`): caixa [comprimento, altura, largura], esfera [raio], redondas [raio, comprimento], em metros.
static func shape(p: Dictionary) -> Mesh:
	var m: Array = p.size.map(func(v: Variant) -> float: return Grid.units(maxf(float(v), MIN_PART)))
	match String(p.shape):
		"sphere":
			var ball := SphereMesh.new()
			ball.radius = m[0]
			ball.height = m[0] * 2.0
			return ball
		"cylinder":
			var tube := CylinderMesh.new()
			tube.top_radius = m[0]
			tube.bottom_radius = m[0]
			tube.height = m[1]
			return tube
		"capsule":
			var pod := CapsuleMesh.new()
			pod.radius = m[0]
			pod.height = maxf(m[1], m[0] * 2.0)
			pod.radial_segments = 40
			pod.rings = 10
			return pod
	var box := BoxMesh.new()
	box.size = Vector3(m[0], m[1], m[2])
	return box


static var _crater: ArrayMesh


## A cova em raios: o meio é plano (a tigela é da placa), a borda sobe e a terra jogada desce até o chão.
static func _bowl() -> ArrayMesh:
	if _crater == null:
		_crater = _build(PackedFloat32Array(RINGS), AROUND, PackedFloat32Array())
	return _crater


## A mesma cova pousada no relevo em volta de `at`, com raio `radius` (u): vãos de uma célula, ou mais largos na cova enorme; onde o chão
## sobe entre dois pontos da malha, os dois sobem com ele, e a terra jogada nunca fica por baixo.
static func _bowl_on(at: Vector3, radius: float) -> ArrayMesh:
	var gap := maxf(1.0 / radius, 1.0 / FINEST)
	var rings := PackedFloat32Array([0.0])
	for i in RINGS.size() - 1:
		var parts := maxi(ceili((RINGS[i + 1] - RINGS[i]) / gap), 1)
		for k in parts:
			rings.append(lerpf(RINGS[i], RINGS[i + 1], float(k + 1) / parts))
	var around := maxi(AROUND, ceili(TAU * 1.8 / gap))
	var base := Grid.lift_at(at.x, at.z)
	var spokes := PackedVector2Array()
	for a in around * 2: # um raio por ponto e um por meio de vão
		spokes.append(Vector2.from_angle(PI * a / around) * radius)
	var high := PackedFloat32Array()
	for r in rings:
		for a in around:
			high.append(Grid.lift_at(at.x + spokes[a * 2].x * r, at.z + spokes[a * 2].y * r) - base)
	var lifts := high.duplicate()
	for i in rings.size():
		for a in around:
			var here := i * around + a
			var beside := i * around + (a + 1) % around
			_raise(lifts, high, here, beside, at, spokes[a * 2 + 1] * rings[i], base)
			if i + 1 < rings.size():
				var middle := (rings[i] + rings[i + 1]) * 0.5
				_raise(lifts, high, here, here + around, at, spokes[a * 2] * middle, base)
				_raise(lifts, high, beside, here + around, at, spokes[a * 2 + 1] * middle, base) # a diagonal
	for i in lifts.size():
		lifts[i] /= radius
	return _build(rings, around, lifts)


## O chão no meio de um vão passa da reta entre as duas pontas: elas sobem o que falta.
static func _raise(lifts: PackedFloat32Array, high: PackedFloat32Array, one: int, other: int, at: Vector3, middle: Vector2, base: float) -> void:
	var bump := Grid.lift_at(at.x + middle.x, at.z + middle.y) - base - (high[one] + high[other]) * 0.5
	if bump > 0.0:
		lifts[one] = maxf(lifts[one], high[one] + bump)
		lifts[other] = maxf(lifts[other], high[other] + bump)


static func _build(rings: PackedFloat32Array, around: int, lifts: PackedFloat32Array) -> ArrayMesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for i in rings.size():
		for a in around + 1:
			var turn := TAU * (a % around) / around
			var r: float = rings[i]
			var up := 0.0
			if r > 0.90 and r < 1.8:
				var rough := 1.0 + 0.16 * sin(turn * 3.0 + 1.1) + 0.12 * sin(turn * 7.0 + i) + 0.10 * (S.luck("borda", (a % around) * 7 + i, 1) - 0.5)
				up = RIM * (smoothstep(0.90, 1.02, r) if r <= 1.02 else pow(1.8 - r, 2.0) / 0.6084) * rough
			if not lifts.is_empty():
				up += lifts[i * around + a % around]
			tool.set_uv(Vector2(r, float(a) / around))
			tool.add_vertex(Vector3(cos(turn) * r, up, sin(turn) * r))
	for i in rings.size() - 1:
		for a in around:
			var at := i * (around + 1) + a
			for v in [at, at + around + 1, at + 1, at + 1, at + around + 1, at + around + 2]:
				tool.add_index(v)
	tool.generate_normals()
	return tool.commit()


func _smoking() -> bool:
	for id in marks:
		if marks[id].smoke != null:
			return true
	return false


## Idade de cada marca: a brasa apaga em horas, a cova some em anos. Chamado quando o servidor diz a hora, não por quadro.
func refresh() -> void:
	var now: float = host.now_ms()
	var white: float = host.snow()
	for id in marks:
		var mark: Dictionary = marks[id]
		var hours := maxf((now - mark.at_ms) / S.HOUR_MS, 0.0)
		var heat := exp(-hours / HOT_H)
		var worn := clampf(hours / 24.0 / WORN_DAYS, 0.0, 1.0)
		if mark.crater != null:
			_put(mark.crater, {"heat": heat, "worn": worn, "snow": white})
		if mark.hull != null:
			for piece in mark.hull.get_children():
				_put(piece, {"heat": heat, "worn": worn, "snow": white, "front": -mark.dir})
		var smokes: float = 1.0 - smoothstep(0.3, 1.0, hours / SMOKES_H)
		if smokes > 0.0 and mark.smoke == null:
			mark.smoke = _piece(mark.node, Kit.mesh("cloud40"), SMOKE)
			mark.smoke.custom_aabb = AABB(Vector3(-40.0, 0.0, -40.0), Vector3(80.0, 60.0, 80.0))
			_put(mark.smoke, {"wide": clampf(mark.radius * 0.7, 0.35, 12.0), "tall": clampf(9.0 + mark.radius * 6.0, 9.0, 55.0)})
		elif smokes <= 0.0 and mark.smoke != null:
			mark.smoke.queue_free()
			mark.smoke = null
		if mark.smoke != null:
			var push: Vector2 = host.wind()
			var lit: Color = host.light()
			_put(mark.smoke, {"presence": smokes, "heat": heat, "wind": Vector3(push.x, 0.0, push.y), "smoke": lit * Color(0.62, 0.58, 0.54)})
	set_process(_smoking())


func _process(delta: float) -> void:
	if host.paused:
		return
	clock += delta
	for id in marks:
		if marks[id].smoke != null:
			_put(marks[id].smoke, {"clock": clock})


static func _put(node: MeshInstance3D, values: Dictionary) -> void:
	var m: ShaderMaterial = node.material_override
	for key in values:
		m.set_shader_parameter(key, values[key])
