extends "res://Scenes/render/airplane.gd"
## #1504: o dirigível das linhas do cenário (`Craft: "airship"`): 62 m de balão em gomos, cauda em cruz, cabine e letreiro aceso embaixo, com um farol que varre a rua à noite. Move-se como o avião.

const NIGHT := preload("res://Scenes/render/urban_front.gd") ## a mesma noite das vitrines
const BAG := [[-31.0, 0.3, 0.0], [-28.5, 2.2, 0.0], [-23.0, 4.6, 0.0], [-14.0, 6.6, 0.0], [-3.0, 7.5, 0.0], [8.0, 7.3, 0.0], [18.0, 6.0, 0.0], [25.0, 3.9, 0.0], [29.5, 1.6, 0.0], [31.0, 0.2, 0.0]]
const CAR := [[-6.0, 0.2, 0.0], [-5.4, 1.1, 0.0], [4.6, 1.25, 0.0], [6.0, 0.7, 0.1], [6.4, 0.1, 0.1]]
const BAG_TONE := Color("4a505c")
const TRIM := Color("23262e")
const LIT := Color("ffcf7a")

static var _bag: ArrayMesh
static var _lit: ArrayMesh

var _lamp: SpotLight3D


func _init() -> void:
	super()
	name = "Airship"
	_body.mesh = _hull()
	var skin := StandardMaterial3D.new()
	skin.vertex_color_use_as_albedo = true
	skin.roughness = 0.55
	skin.metallic = 0.15
	_body.material_override = skin
	var sign_ := MeshInstance3D.new()
	sign_.mesh = _panels()
	var glow := StandardMaterial3D.new()
	glow.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	glow.albedo_color = LIT
	sign_.material_override = glow
	sign_.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(sign_)
	_lamp = SpotLight3D.new()
	_lamp.position = Vector3(0, -9.6, 4.0)
	_lamp.light_color = Color("fff0cc")
	_lamp.light_energy = 7.0
	_lamp.spot_range = Grid.units(170.0)
	_lamp.spot_angle = 9.0
	_lamp.shadow_enabled = false
	add_child(_lamp)


func fly(at: Vector3, way: Vector2, bank: float, dive: float) -> void:
	super(at, way, bank * 0.3, dive * 0.4)
	var glow: Variant = NIGHT.vitrine().get_shader_parameter("glow") # nulo antes do primeiro céu
	dusk(clampf(glow, 0.0, 1.0) if glow is float else 0.0)
	var t := Time.get_ticks_msec() / 1000.0
	_lamp.rotation = Vector3(-PI / 2.0 + 0.28 * sin(t * 0.31), 0.0, 0.34 * sin(t * 0.47)) # o farol procura sozinho


## O farol e o letreiro só pesam no escuro.
func dusk(dark: float) -> void:
	_lamp.light_energy = 7.0 * dark
	_lamp.visible = dark > 0.05


static func _hull() -> ArrayMesh:
	if _bag != null:
		return _bag
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	_loft(tool, BAG, Vector3.ZERO, BAG_TONE)
	_loft(tool, CAR, Vector3(0, -8.3, 3.0), TRIM)
	for turn in 4: # a cauda em cruz
		var out := Vector3(cos(PI / 4.0 + turn * PI / 2.0), sin(PI / 4.0 + turn * PI / 2.0), 0)
		_plate(tool, out * 2.6 + Vector3(0, 0, -21.0), out * 9.0 + Vector3(0, 0, -25.5), 9.0, 5.0)
	for side: float in [-1.0, 1.0]: # os dois motores, em braços
		_loft(tool, [[-1.6, 0.15, 0.0], [-1.0, 0.7, 0.0], [1.2, 0.75, 0.0], [1.7, 0.2, 0.0]], Vector3(4.2 * side, -7.6, -3.0), TRIM)
		_plate(tool, Vector3(1.0 * side, -7.9, -3.0), Vector3(3.8 * side, -7.6, -3.0), 0.8, 0.8)
	tool.generate_normals()
	_bag = tool.commit()
	return _bag


## Chapa fina de dois lados da raiz à ponta.
static func _plate(tool: SurfaceTool, root: Vector3, tip: Vector3, chord_root: float, chord_tip: float) -> void:
	tool.set_color(TRIM)
	tool.set_smooth_group(-1)
	var a := root + Vector3(0, 0, chord_root * 0.5)
	var b := tip + Vector3(0, 0, chord_tip * 0.5)
	var c := tip - Vector3(0, 0, chord_tip * 0.5)
	var d := root - Vector3(0, 0, chord_root * 0.5)
	_quad(tool, a, b, c, d)
	_quad(tool, d, c, b, a)


## O letreiro dos dois lados do balão e as janelas da cabine.
static func _panels() -> ArrayMesh:
	if _lit != null:
		return _lit
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for side: float in [-1.0, 1.0]:
		for k in 9: # as letras não se leem de longe: blocos acesos de alturas diferentes
			var z := -9.0 + k * 2.2
			var tall := 0.9 + 0.5 * float((k * 5) % 3)
			_slab(tool, Vector3(7.62 * side, 0.4, z), 1.5, tall, side)
		for k in 7:
			_slab(tool, Vector3(1.32 * side, -8.1, -1.4 + k * 1.3), 0.8, 0.35, side)
	tool.generate_normals()
	_lit = tool.commit()
	return _lit


static func _slab(tool: SurfaceTool, at: Vector3, wide: float, tall: float, side: float) -> void:
	var z := Vector3(0, 0, wide * 0.5 * side)
	var y := Vector3(0, tall, 0)
	_quad(tool, at - z - y, at - z + y, at + z + y, at + z - y)
