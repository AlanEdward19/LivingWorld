extends Node3D
## #575: o primeiro plano do fundo do título: uma cerca de madeira e o capim alto entre a câmera e a vila. Parado no mundo, enquanto a câmera
## passa devagar, é ele que dá a profundidade. Duas malhas por lugar, dois desenhos, nada por quadro.

const Village := preload("res://Scenes/menu/menu_village.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Grid := preload("res://Scenes/grid.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Palette := preload("res://Scenes/render/palette.gd")
const Street := preload("res://Scenes/render/street_pieces.gd")

const FENCE_AWAY := 19.0 ## da câmera à cerca (células)
const SPAN := 14 ## vãos de cerca de cada lado do meio
const BAY := 1.5 ## um vão (células)
const TUFTS := 420


func _init() -> void:
	name = "Front"


func build(place: Dictionary) -> void:
	var eye := Village.eye(place.reach)
	position = Vector3(place.focus.x + 0.5, 0.0, place.focus.y + 0.5)
	rotation.y = place.angle
	_add("Fence", _fence(eye.z - FENCE_AWAY))
	_add("Grass", _grass(eye.z, place))


static func material() -> StandardMaterial3D:
	var made := StandardMaterial3D.new()
	made.vertex_color_use_as_albedo = true
	made.vertex_color_is_srgb = true
	made.roughness = 1.0
	made.cull_mode = BaseMaterial3D.CULL_DISABLED # a lâmina de capim se vê dos dois lados
	return made


func _add(title: String, mesh: ArrayMesh) -> void:
	var node := MeshInstance3D.new()
	node.name = title
	node.mesh = mesh
	node.material_override = material()
	add_child(node)


## Estacas tortas e dois varões, com um vão aberto no meio: a porteira por onde o olho entra.
func _fence(z: float) -> ArrayMesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var high := Grid.units(1.3)
	var last := Vector3.INF
	for i in range(-SPAN, SPAN + 1):
		if absi(i) < 2:
			last = Vector3.INF
			continue
		var n := Vector2i(i, 575)
		var foot := Vector3(i * BAY + (Scenery.cell_hash(n, 1) - 0.5) * 0.2, 0.0, z + (Scenery.cell_hash(n, 2) - 0.5) * 0.5 + absf(i) * 0.12)
		var lean := Vector3((Scenery.cell_hash(n, 3) - 0.5) * 0.16, high * (0.92 + Scenery.cell_hash(n, 4) * 0.22), 0.0)
		_beam(tool, foot, foot + lean, 0.06, Street.WOOD.darkened(0.25 + Scenery.cell_hash(n, 5) * 0.2))
		if last != Vector3.INF:
			for k: float in [0.42, 0.8]:
				var sag := (Scenery.cell_hash(n, int(k * 100)) - 0.5) * 0.1
				_beam(tool, last + Vector3(-0.08, high * k + sag, 0.0), foot + Vector3(0.08, high * k - sag, 0.0), 0.035, Street.WOOD.darkened(0.12 + Scenery.cell_hash(n, 8) * 0.2))
		last = foot
	return tool.commit()


static func _beam(tool: SurfaceTool, a: Vector3, b: Vector3, half: float, color: Color) -> void:
	var along := (b - a).normalized()
	var side := along.cross(Vector3(0, 0, 1)).normalized() * half
	var out := along.cross(side).normalized() * half
	var ring: Array[Vector3] = [side + out, side - out, -side - out, -side + out]
	for i in 4:
		var p := ring[i]
		var q := ring[(i + 1) % 4]
		_quad(tool, a + p, a + q, b + q, b + p, (p + q).normalized(), color)
	_quad(tool, b + ring[0], b + ring[1], b + ring[2], b + ring[3], along, color)


static func _quad(tool: SurfaceTool, a: Vector3, b: Vector3, c: Vector3, d: Vector3, normal: Vector3, color: Color) -> void:
	for v: Vector3 in [a, b, c, a, c, d]:
		tool.set_normal(normal)
		tool.set_color(color)
		tool.add_vertex(v)


## Capim alto na campina, mais fechado perto da câmera e nos lados; a cor é a do capim da estação.
func _grass(eye_z: float, place: Dictionary) -> ArrayMesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var tint: Array = preload("res://Scenes/render/terrain_surface.gd").season_tint(place.climate)
	var base: Color = Palette.earthy(Palette.GRASS)
	base = Color(base.r * tint[0].x + tint[1].x, base.g * tint[0].y + tint[1].y, base.b * tint[0].z + tint[1].z)
	for i in TUFTS:
		var n := Vector2i(i, 1575)
		var depth := 14.0 + pow(Scenery.cell_hash(n, 1), 1.6) * 16.0
		var wide := depth * Village.LENS_HALF * 1.5
		var foot := Vector3((Scenery.cell_hash(n, 2) * 2.0 - 1.0) * wide, 0.0, eye_z - depth)
		if place.rivers.has(Grid.to_cell(transform * foot)):
			continue
		var tall := Grid.units(0.35 + Scenery.cell_hash(n, 3) * 0.5)
		for blade in 5:
			var a := TAU * Scenery.cell_hash(n, 10 + blade)
			var root := foot + Vector3(cos(a), 0, sin(a)) * 0.07
			var tip := root + Vector3(cos(a) * tall * 0.45, tall * (0.7 + 0.3 * Scenery.cell_hash(n, 20 + blade)), sin(a) * tall * 0.45)
			var side := Vector3(-sin(a), 0, cos(a)) * 0.028
			for v: Array in [[root - side, base.darkened(0.35)], [root + side, base.darkened(0.35)], [tip, base.lightened(0.12)]]:
				tool.set_normal(Vector3.UP)
				tool.set_color(v[1])
				tool.add_vertex(v[0])
	return tool.commit()


const PUFFS := 30 ## tufos por chaminé: juntos viram um fio contínuo
static var _tuft: ImageTexture


## A fumaça das chaminés vista de perto: tufos macios virados para a câmera, que se juntam num fio e se desfazem no alto. A do jogo é uma
## bolinha de poucas faces, feita para se ver de longe; de perto parecia bolha.
static func plume(points: PackedVector3Array) -> GPUParticles3D:
	var out := BuildingRenderer._smoke_at(points)
	out.amount = PUFFS * points.size()
	out.lifetime = 5.0
	out.preprocess = out.lifetime
	out.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var process := out.process_material as ParticleProcessMaterial # é deste sistema (`_smoke_at` o duplica)
	process.spread = 5.0
	process.scale_min = 0.7
	process.scale_max = 1.3
	process.color = Color(0.92, 0.76, 0.76, 0.42)
	if _tuft == null:
		var image := Image.create(32, 32, false, Image.FORMAT_RGBA8)
		for y in 32:
			for x in 32:
				var away := Vector2(x - 15.5, y - 15.5).length() / 16.0
				image.set_pixel(x, y, Color(1, 1, 1, pow(clampf(1.0 - away, 0.0, 1.0), 1.5)))
		_tuft = ImageTexture.create_from_image(image)
	var material := StandardMaterial3D.new()
	material.albedo_texture = _tuft
	material.vertex_color_use_as_albedo = true
	material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.billboard_mode = BaseMaterial3D.BILLBOARD_PARTICLES
	var quad := QuadMesh.new()
	quad.size = Vector2.ONE * 0.5
	quad.material = material
	out.draw_pass_1 = quad
	return out
