extends Node3D
## #1369: as pedras que enfraquecem quem tem poder (`Presentation.stones`): um punhado de cristais que nasce do chão, com o miolo aceso, luz que respira e pó que sobe. O lugar e o alcance vêm do
## motor (`at`: x, y, raio em células); a cor, o tamanho e a luz, do dado. Um material por tipo; a luz só existe perto da câmera.

const Grid := preload("res://Scenes/grid.gd")
const CRYSTAL := preload("res://shaders/world/crystal.gdshader")
const LIT := 60.0 ## a que distância a luz some
const SPIKES := 7

static var kinds: Dictionary = {} ## tipo -> {core, body, light, feel, at}: também lido por `weak_view.gd`

var view ## `world_view.gd`
var _waiting: Array = [] ## as que ainda não têm chão desenhado embaixo
var _left := 0.0


static func parse(raw: Variant) -> Dictionary:
	var out := {}
	for one in raw.get("stones", []) if raw is Dictionary and raw.get("stones") is Array else []:
		if not (one is Dictionary and one.get("type") is String and one.get("colors") is Array and one.colors.size() == 3):
			continue
		out[one.type] = {"core": Color(String(one.colors[0])), "body": Color(String(one.colors[1])), "light": Color(String(one.colors[2])), "size": float(one.get("sizeM", 1.0)),
			"power": float(one.get("light", 1.5)), "feel": String(one.get("feel", "pain")), "at": one.get("at") if one.get("at") is Array else []}
	return out


static func open(app, raw: Variant) -> void:
	var old = app.world_view.get_node_or_null("Stones")
	if old != null:
		old.name = "OldStones"
		old.queue_free()
	kinds = parse(raw)
	if kinds.values().all(func(kind: Dictionary) -> bool: return kind.at.is_empty()):
		return
	var layer: Node3D = new()
	layer.name = "Stones"
	layer.view = app.world_view
	app.world_view.add_child(layer)
	layer._grow()


func _grow() -> void:
	for type: String in kinds:
		var kind: Dictionary = kinds[type]
		var skin := ShaderMaterial.new()
		skin.shader = CRYSTAL
		skin.set_shader_parameter("core", kind.core)
		skin.set_shader_parameter("body", kind.body)
		skin.set_shader_parameter("glow", 0.35 + 0.5 * kind.power)
		for spot in kind.at:
			var at := Vector3(float(spot[0]) + 0.5, 0, float(spot[1]) + 0.5)
			var stone := Node3D.new()
			stone.position = at
			stone.visible = false
			add_child(stone)
			_waiting.append(stone)
			_cluster(stone, kind, skin, hash(Vector2i(int(spot[0]), int(spot[1]))))


## O chão de cada pedaço do mapa nasce depois: a pedra aparece quando o dela está pronto, e aí isto para.
func _process(delta: float) -> void:
	_left -= delta
	if _left > 0.0:
		return
	_left = 0.5
	for stone: Node3D in _waiting.duplicate():
		var high: float = view.ground_at(stone.position)
		if not is_nan(high):
			stone.position.y = high
			stone.visible = true
			_waiting.erase(stone)
	set_process(not _waiting.is_empty())


func _cluster(stone: Node3D, kind: Dictionary, skin: ShaderMaterial, salt: int) -> void:
	var tall := Grid.units(kind.size)
	var body := MeshInstance3D.new()
	body.mesh = cluster(tall, salt)
	body.material_override = skin
	body.visibility_range_end = 220.0
	stone.add_child(body)
	var lamp := OmniLight3D.new()
	lamp.light_color = kind.light
	lamp.light_energy = kind.power
	lamp.omni_range = maxf(tall * 6.0, 2.0)
	lamp.position.y = tall * 0.7
	lamp.distance_fade_enabled = true
	lamp.distance_fade_begin = LIT * 0.6
	lamp.distance_fade_length = LIT * 0.4
	stone.add_child(lamp)
	var dust := CPUParticles3D.new()
	dust.amount = 14
	dust.lifetime = 3.2
	dust.preprocess = 3.0
	dust.emission_shape = CPUParticles3D.EMISSION_SHAPE_SPHERE
	dust.emission_sphere_radius = tall * 0.6
	dust.direction = Vector3.UP
	dust.spread = 25.0
	dust.gravity = Vector3.ZERO
	dust.initial_velocity_min = 0.08
	dust.initial_velocity_max = 0.28
	dust.scale_amount_min = 0.5
	dust.visibility_range_end = 45.0
	var mote := QuadMesh.new()
	mote.size = Vector2.ONE * 0.035
	var shine := StandardMaterial3D.new()
	shine.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	shine.billboard_mode = BaseMaterial3D.BILLBOARD_ENABLED
	shine.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	shine.blend_mode = BaseMaterial3D.BLEND_MODE_ADD
	shine.albedo_color = Color(kind.light, 0.8)
	mote.material = shine
	dust.mesh = mote
	dust.position.y = tall * 0.35
	stone.add_child(dust)


## Prismas de seis lados com ponta, abertos em leque: o do meio é o mais alto. `UV.y` vai do pé (0) à ponta (1), para o miolo aceso.
static func cluster(tall: float, salt: int) -> ArrayMesh:
	var dice := RandomNumberGenerator.new()
	dice.seed = salt
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for i in SPIKES:
		var turn := TAU * i / (SPIKES - 1) + dice.randf_range(-0.3, 0.3)
		var lean := 0.0 if i == SPIKES - 1 else dice.randf_range(0.35, 0.8)
		var high := tall * (1.0 if i == SPIKES - 1 else dice.randf_range(0.4, 0.75))
		var wide := high * dice.randf_range(0.13, 0.19)
		var basis := Basis(Vector3(cos(turn), 0, sin(turn)).cross(Vector3.UP).normalized(), -lean)
		var foot := Vector3(cos(turn), 0, sin(turn)) * (0.0 if lean == 0.0 else tall * 0.16) - Vector3(0, tall * 0.08, 0)
		for k in 6:
			var a := TAU * k / 6.0
			var b := TAU * (k + 1) / 6.0
			var low_a := foot + basis * Vector3(cos(a) * wide * 0.8, 0, sin(a) * wide * 0.8)
			var low_b := foot + basis * Vector3(cos(b) * wide * 0.8, 0, sin(b) * wide * 0.8)
			var top_a := foot + basis * Vector3(cos(a) * wide, high * 0.72, sin(a) * wide)
			var top_b := foot + basis * Vector3(cos(b) * wide, high * 0.72, sin(b) * wide)
			var tip := foot + basis * Vector3(wide * 0.25, high, 0)
			_face(tool, [low_a, top_a, top_b], [0.0, 0.72, 0.72])
			_face(tool, [low_a, top_b, low_b], [0.0, 0.72, 0.0])
			_face(tool, [top_a, tip, top_b], [0.72, 1.0, 0.72])
	return tool.commit()


static func _face(tool: SurfaceTool, points: Array, high: Array) -> void:
	var out: Vector3 = (points[2] - points[0]).cross(points[1] - points[0]).normalized()
	for i in 3:
		tool.set_normal(out)
		tool.set_uv(Vector2(0, high[i]))
		tool.add_vertex(points[i])
