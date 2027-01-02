extends RefCounted
## #1504: o que só aparece de noite: o globo aceso dos postes de praça e, tirados do nome do prédio, o facho que gira no farol e a luz fraca em poucas janelas
## do galpão abandonado (o esconderijo). É material que acende, sem luz de verdade: não pesa na placa de vídeo. A hora vem de `tower_front.night`.

const Grid := preload("res://Scenes/grid.gd")

const LIGHTHOUSE := "farol da"
const HIDEOUT := "galpão abandonado"
const BEAM_M := 55.0 ## comprimento de cada facho
const BEAM_WIDE_M := 7.0 ## largura na ponta
const TURN_S := 9.0 ## segundos de uma volta
const GLOBE_M := 3.8 ## altura do globo do poste de praça (`plot_layer`, em metros)
const POOL_M := 5.0 ## diâmetro da mancha de luz no chão
const UseFx := preload("res://Scenes/render/use_fx.gd")
const PANE_M := Vector2(0.9, 0.8) ## a fresta de luz numa janela
## [posição ao longo da fachada (-0,5 a 0,5), andar (0 = térreo), fachada (0 = da porta, 1 e -1 = as dos lados), força]
const PANES := [[-0.27, 1, 0, 1.0], [0.31, 1, 0, 0.6], [0.12, 1, 1, 0.8]]

static var _night := 0.0
static var _beam: StandardMaterial3D
static var _lamp: StandardMaterial3D
static var _panes := {} ## força -> material
static var _globe: StandardMaterial3D
static var _pool: StandardMaterial3D
static var _lamp_parts: Array = []


## O facho: gira enquanto está à vista.
class Beam:
	extends Node3D

	func _process(delta: float) -> void:
		if visible:
			rotate_y(delta * TAU / TURN_S)


static func night(glow: float) -> void:
	_night = clampf(glow / 1.3, 0.0, 1.0)
	_paint()


static func _paint() -> void:
	if _globe != null:
		_globe.emission_energy_multiplier = 2.6 * _night
		_pool.albedo_color = Color(Color("ff9f45"), 0.4 * _night)
	if _beam != null:
		_beam.albedo_color = Color(1.0, 0.93, 0.72, 0.12 * _night)
		_lamp.albedo_color = Color("8a8878").lerp(Color("fff3c8"), _night)
	for strength: float in _panes:
		(_panes[strength] as StandardMaterial3D).albedo_color = Color(Color("e0a04a"), 0.75 * strength * _night)


## O que o poste de praça ganha: o globo que acende, por cima do de dia, e a mancha no chão (pintura somada, como a de `lamp_glow.gd`). [[malha, material]],
## em metros, do pé do poste; `plot_layer` repete em lote.
static func street_lamp() -> Array:
	if _lamp_parts.is_empty():
		_globe = StandardMaterial3D.new()
		_globe.albedo_color = Color("f3ead0")
		_globe.emission_enabled = true
		_globe.emission = Color("ffc860")
		_pool = _unshaded(true)
		_pool.blend_mode = BaseMaterial3D.BLEND_MODE_ADD
		_pool.albedo_texture = UseFx._soft_dot()
		_pool.disable_fog = true
		var shade := CylinderMesh.new()
		shade.bottom_radius = 0.18
		shade.top_radius = 0.26
		shade.height = 0.4
		shade.radial_segments = 8
		shade.rings = 1
		var tool := SurfaceTool.new()
		tool.append_from(shade, 0, Transform3D(Basis.IDENTITY, Vector3(0, GLOBE_M, 0)))
		var floor_patch := PlaneMesh.new()
		floor_patch.size = Vector2(POOL_M, POOL_M)
		var ground := SurfaceTool.new()
		ground.append_from(floor_patch, 0, Transform3D(Basis.IDENTITY, Vector3(0, 0.09, 0)))
		_lamp_parts = [[tool.commit(), _globe], [ground.commit(), _pool]]
		_paint()
	return _lamp_parts


static func dress(node: Node3D, info: Dictionary, name: String) -> void:
	var said := name.to_lower()
	if info.footprint.is_empty():
		return
	if LIGHTHOUSE in said:
		_lighthouse(node, info)
	elif HIDEOUT in said:
		_hideout(node, info)


## A planta em unidades.
static func _plan(info: Dictionary) -> Rect2:
	var out := Rect2(Vector2(info.cell + info.footprint[0].cell), Vector2.ONE)
	for entry in info.footprint:
		out = out.merge(Rect2(Vector2(info.cell + entry.cell), Vector2.ONE))
	return Rect2(out.position * Grid.CELL, out.size * Grid.CELL)


static func _lighthouse(node: Node3D, info: Dictionary) -> void:
	var plan := _plan(info)
	var foot := Grid.on_ground(Vector3(plan.get_center().x, 0, plan.get_center().y)).y
	var at := Vector3(plan.get_center().x, foot + Grid.floor_height() * int(info.floors) + 1.2, plan.get_center().y) # o meio da sala de vidro
	if _beam == null:
		_beam = _unshaded(true)
		_beam.blend_mode = BaseMaterial3D.BLEND_MODE_ADD
		_lamp = _unshaded(false)
		var fade := Gradient.new()
		fade.set_color(0, Color.WHITE)
		fade.set_color(1, Color(1, 1, 1, 0))
		var reach := GradientTexture2D.new()
		reach.gradient = fade
		reach.width = 4
		reach.fill_to = Vector2(0, 0.5) # a lateral do cone usa a metade de cima da textura: da lanterna à ponta o facho some
		_beam.albedo_texture = reach
		_paint()
	var bulb := MeshInstance3D.new()
	var ball := SphereMesh.new()
	ball.radius = Grid.units(0.7)
	ball.height = Grid.units(1.4)
	ball.material = _lamp
	bulb.mesh = ball
	bulb.position = at
	bulb.name = "LighthouseLamp"
	node.add_child(bulb)
	var turn := Beam.new()
	turn.name = "LighthouseBeam"
	turn.position = at
	var cone := CylinderMesh.new()
	cone.top_radius = Grid.units(0.3)
	cone.bottom_radius = Grid.units(BEAM_WIDE_M / 2.0)
	cone.height = Grid.units(BEAM_M)
	cone.radial_segments = 14
	cone.rings = 1
	cone.cap_top = false
	cone.cap_bottom = false
	cone.material = _beam
	for side: float in [-1.0, 1.0]: # dois fachos opostos
		var ray := MeshInstance3D.new()
		ray.mesh = cone
		ray.rotation.x = -side * PI / 2.0
		ray.position = Vector3(0, 0, side * Grid.units(BEAM_M) / 2.0)
		ray.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		turn.add_child(ray)
	node.add_child(turn)


static func _hideout(node: Node3D, info: Dictionary) -> void:
	var plan := _plan(info)
	var out: Vector3 = node.get_meta("door_out", Vector3(0, 0, 1))
	var middle := Vector3(plan.get_center().x, 0, plan.get_center().y)
	var ground := Grid.on_ground(middle).y
	for i in PANES.size():
		var pane: Array = PANES[i]
		var face := out if int(pane[2]) == 0 else Vector3(out.z, 0, out.x) * float(pane[2])
		var along := Vector3(face.z, 0, face.x).abs()
		var reach := absf(face.x) * plan.size.x / 2.0 + absf(face.z) * plan.size.y / 2.0
		var broad := along.x * plan.size.x + along.z * plan.size.y
		var floor_at := minf(float(pane[1]), int(info.floors) - 1)
		var glow := MeshInstance3D.new()
		var quad := QuadMesh.new()
		quad.size = Vector2(Grid.units(PANE_M.x), Grid.units(PANE_M.y))
		quad.material = _pane(float(pane[3]))
		glow.mesh = quad
		glow.position = middle + face * (reach + 0.12) + along * broad * float(pane[0]) + Vector3(0, ground + Grid.floor_height() * floor_at + Grid.units(1.5), 0)
		glow.rotation.y = atan2(face.x, face.z)
		glow.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		glow.name = "HideoutGlow%d" % i
		node.add_child(glow)


static func _pane(strength: float) -> StandardMaterial3D:
	if not _panes.has(strength):
		_panes[strength] = _unshaded(true)
		_paint()
	return _panes[strength]


static func _unshaded(clear: bool) -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.cull_mode = BaseMaterial3D.CULL_DISABLED
	if clear:
		material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	material.set_meta("own_paint", true)
	return material
