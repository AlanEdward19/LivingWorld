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
	var mark := {"node": node, "crater": null, "hull": null, "smoke": null, "at_ms": w.at_ms, "cell": w.cell, "wants": w.design_id, "dir": w.dir, "radius": Grid.units(w.crater_m) * 0.5}
	marks[w.id] = mark
	if w.crater_m > 0.0:
		var crater := _piece(node, _bowl(), CRATER)
		crater.position.y = LIFT
		crater.scale = Vector3.ONE * mark.radius
		var onward := Vector2(-w.dir.x, -w.dir.z)
		_put(crater, {"radius": mark.radius, "deep": DEEP, "onward": onward.normalized() if onward.length() > 0.01 else Vector2.ZERO})
		mark.crater = crater
	if w.design_id > 0:
		_hull(mark, w)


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
	hull.rotation.y = atan2(-flat.z, flat.x) if flat.length() > 0.01 else 0.4
	hull.rotation.z = -LEAN if long > 0.4 else 0.0 # a ponta enterrada na terra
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
	if _crater != null:
		return _crater
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for i in RINGS.size():
		for a in AROUND + 1:
			var turn := TAU * (a % AROUND) / AROUND
			var r: float = RINGS[i]
			var rough := 1.0 + 0.16 * sin(turn * 3.0 + 1.1) + 0.12 * sin(turn * 7.0 + i) + 0.10 * (S.luck("borda", (a % AROUND) * 7 + i, 1) - 0.5)
			var up := 0.0
			if r > 0.90 and r < 1.8:
				up = RIM * (smoothstep(0.90, 1.02, r) if r <= 1.02 else pow(1.8 - r, 2.0) / 0.6084) * rough
			tool.set_uv(Vector2(r, float(a) / AROUND))
			tool.add_vertex(Vector3(cos(turn) * r, up, sin(turn) * r))
	for i in RINGS.size() - 1:
		for a in AROUND:
			var at := i * (AROUND + 1) + a
			for v in [at, at + AROUND + 1, at + 1, at + 1, at + AROUND + 1, at + AROUND + 2]:
				tool.add_index(v)
	tool.generate_normals()
	_crater = tool.commit()
	return _crater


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
