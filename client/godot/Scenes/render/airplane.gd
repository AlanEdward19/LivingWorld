extends Node3D
## #1369: o avião das linhas do cenário (`emergency_layer.gd` o move): fuselagem torneada de 27 m, asas enflechadas, dois motores e cauda, numa malha só. Em pane, o motor da direita arde e solta
## fumaça preta. Medidas em metros; o nó é escalado para a unidade do mapa.

const Grid := preload("res://Scenes/grid.gd")
const SKIN := preload("res://shaders/world/airplane.gdshader")
const SIDES := 18
const HULL := [[-13.5, 0.12, 0.75], [-12.0, 0.45, 0.62], [-9.5, 0.98, 0.32], [-6.5, 1.42, 0.08], [-3.0, 1.5, 0.0], [6.5, 1.5, 0.0], [9.5, 1.44, -0.03], [11.3, 1.18, -0.14], [12.6, 0.74, -0.3], [13.3, 0.32, -0.42], [13.5, 0.02, -0.45]] ## [z, raio, meio]
const ENGINE := Vector3(-4.6, -1.35, 2.2) ## o motor em pane

static var _mesh: ArrayMesh

var _smoke: GPUParticles3D
var _fire: GPUParticles3D
var _glow: OmniLight3D
var _body: MeshInstance3D


func _init() -> void:
	name = "Airplane"
	scale = Vector3.ONE * Grid.units(1.0)
	_body = MeshInstance3D.new()
	_body.mesh = shape()
	var skin := ShaderMaterial.new()
	skin.shader = SKIN
	_body.material_override = skin
	_body.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
	add_child(_body)


## `bank`: quanto pende (rad); `dive`: o nariz para baixo (rad).
func fly(at: Vector3, way: Vector2, bank: float, dive: float) -> void:
	position = at
	rotation = Vector3(dive, atan2(way.x, way.y), bank)


func dusk(dark: float) -> void:
	(_body.material_override as ShaderMaterial).set_shader_parameter("night", dark)


func burn(on: bool) -> void:
	if on and _smoke == null:
		_smoke = _trail(Color(0.07, 0.07, 0.08, 0.72), Color(0.3, 0.3, 0.32, 0.0), 160, 7.0, 1.1, 7.0, false)
		_fire = _trail(Color(1.0, 0.72, 0.22, 0.95), Color(0.9, 0.16, 0.03, 0.0), 40, 0.5, 0.9, 0.35, true)
		_glow = OmniLight3D.new()
		_glow.light_color = Color(1.0, 0.55, 0.2)
		_glow.omni_range = Grid.units(26.0)
		_glow.light_energy = 3.0
		_glow.position = ENGINE
		add_child(_glow)
	for one in [_smoke, _fire]:
		if one != null:
			one.emitting = on
	if _glow != null:
		_glow.visible = on


func _trail(from: Color, to: Color, many: int, life: float, small: float, big: float, hot: bool) -> GPUParticles3D:
	var node := GPUParticles3D.new()
	node.amount = many
	node.lifetime = life
	node.local_coords = false
	node.position = ENGINE + Vector3(0, 0, -1.6)
	node.visibility_aabb = AABB(Vector3(-400, -200, -400), Vector3(800, 400, 800))
	var unit := Grid.units(1.0)
	var way := ParticleProcessMaterial.new()
	way.direction = Vector3(0, 0.25, -1)
	way.spread = 14.0
	way.initial_velocity_min = 2.0 * unit
	way.initial_velocity_max = 5.0 * unit
	way.gravity = Vector3(0.4, 0.9, 0) * unit
	way.angle_min = 0.0
	way.angle_max = 360.0
	var grow := Curve.new()
	grow.max_value = maxf(small, big)
	grow.add_point(Vector2(0, small))
	grow.add_point(Vector2(1, big))
	var sized := CurveTexture.new()
	sized.curve = grow
	way.scale_curve = sized
	var fade := Gradient.new()
	fade.set_color(0, from)
	fade.set_color(1, to)
	var faded := GradientTexture1D.new()
	faded.gradient = fade
	way.color_ramp = faded
	node.process_material = way
	var puff := QuadMesh.new()
	puff.size = Vector2.ONE * 2.0 * unit
	var paint := StandardMaterial3D.new()
	paint.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED if hot else BaseMaterial3D.SHADING_MODE_PER_VERTEX
	paint.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	paint.blend_mode = BaseMaterial3D.BLEND_MODE_ADD if hot else BaseMaterial3D.BLEND_MODE_MIX
	paint.billboard_mode = BaseMaterial3D.BILLBOARD_PARTICLES
	paint.vertex_color_use_as_albedo = true
	var soft := GradientTexture2D.new()
	soft.fill = GradientTexture2D.FILL_RADIAL
	soft.fill_from = Vector2(0.5, 0.5)
	soft.fill_to = Vector2(0.5, 0.0)
	var round_off := Gradient.new()
	round_off.set_color(0, Color.WHITE)
	round_off.set_color(1, Color(1, 1, 1, 0))
	soft.gradient = round_off
	paint.albedo_texture = soft
	puff.material = paint
	node.draw_pass_1 = puff
	add_child(node)
	return node


static func shape() -> ArrayMesh:
	if _mesh != null:
		return _mesh
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	_loft(tool, HULL, Vector3.ZERO, Color.RED)
	for s in [-1.0, 1.0]:
		var side: float = s
		_wing(tool, Vector3(1.2 * side, -0.7, 2.6), Vector3(13.0 * side, 0.15, -3.4), 5.4, 1.5, 0.55, 0.14) # asa
		_wing(tool, Vector3(13.0 * side, 0.15, -3.4), Vector3(13.7 * side, 1.7, -4.4), 1.5, 0.6, 0.14, 0.06) # ponta virada
		_wing(tool, Vector3(0.5 * side, 0.85, -10.2), Vector3(5.0 * side, 1.1, -12.7), 2.7, 1.1, 0.26, 0.08) # estabilizador
		_loft(tool, [[-1.9, 0.34, 0.0], [-0.8, 0.72, 0.0], [0.9, 0.86, 0.0], [1.6, 0.8, 0.0], [1.62, 0.62, 0.0], [0.9, 0.05, 0.0]], Vector3(ENGINE.x * side, ENGINE.y, ENGINE.z), Color.BLACK)
	_fin(tool)
	tool.generate_normals()
	_mesh = tool.commit()
	return _mesh


## Anéis [z, raio, altura do meio] ligados em volta.
static func _loft(tool: SurfaceTool, rings: Array, base: Vector3, tone: Color) -> void:
	tool.set_color(tone)
	tool.set_smooth_group(1)
	for i in rings.size() - 1:
		for k in SIDES:
			var quad: Array[Vector3] = []
			for corner in [[i, k], [i + 1, k], [i + 1, k + 1], [i, k + 1]]:
				var ring: Array = rings[corner[0]]
				var turn := TAU * float(int(corner[1]) % SIDES) / SIDES
				quad.append(base + Vector3(cos(turn) * float(ring[1]), sin(turn) * float(ring[1]) + float(ring[2]), float(ring[0])))
			_quad(tool, quad[0], quad[1], quad[2], quad[3])


static func _quad(tool: SurfaceTool, a: Vector3, b: Vector3, c: Vector3, d: Vector3) -> void:
	for point in [a, b, c, a, c, d]:
		tool.add_vertex(point)


## Uma asa da raiz à ponta: a corda anda para a frente (z) e afina; bordo de ataque grosso, de fuga fino.
static func _wing(tool: SurfaceTool, root: Vector3, tip: Vector3, chord_root: float, chord_tip: float, thick_root: float, thick_tip: float) -> void:
	tool.set_color(Color.BLACK)
	tool.set_smooth_group(-1)
	var outline := func(at: Vector3, chord: float, thick: float) -> Array:
		return [at + Vector3(0, 0, chord * 0.5), at + Vector3(0, thick * 0.5, chord * 0.2), at + Vector3(0, 0, -chord * 0.5), at + Vector3(0, -thick * 0.5, chord * 0.2)]
	var a: Array = outline.call(root, chord_root, thick_root)
	var b: Array = outline.call(tip, chord_tip, thick_tip)
	for i in 4:
		var j := (i + 1) % 4
		if tip.x > root.x:
			_quad(tool, a[i], a[j], b[j], b[i])
		else:
			_quad(tool, a[i], b[i], b[j], a[j])
	if tip.x > root.x:
		_quad(tool, b[0], b[1], b[2], b[3])
	else:
		_quad(tool, b[0], b[3], b[2], b[1])


static func _fin(tool: SurfaceTool) -> void:
	tool.set_color(Color.BLACK)
	tool.set_smooth_group(-1)
	var low := [Vector3(0, 1.0, -7.6), Vector3(0.18, 1.0, -10.2), Vector3(0, 1.0, -12.4), Vector3(-0.18, 1.0, -10.2)]
	var high := [Vector3(0, 5.6, -11.7), Vector3(0.06, 5.6, -12.6), Vector3(0, 5.6, -13.6), Vector3(-0.06, 5.6, -12.6)]
	for i in 4:
		var j := (i + 1) % 4
		_quad(tool, low[i], low[j], high[j], high[i])
	_quad(tool, high[0], high[1], high[2], high[3])
