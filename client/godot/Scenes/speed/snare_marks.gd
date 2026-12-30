extends RefCounted
## #1361: o que alguém armou no chão contra quem corre, para quem está perto ver a tempo: a corda esticada, a graxa, o gelo e a areia. O motor diz onde e o quê (`snares` da
## pose); aqui só se desenha. Sem armadilha por perto não há nó nenhum.

const Grid := preload("res://Scenes/grid.gd")
const WIDE := 3.0 ## células: a do meio e as vizinhas
const EDGES := 32 ## os lados do contorno de uma mancha
const LOOKS := {
	"rope": [Color("c9a66b"), 1.0, 0.95], "grease": [Color(0.05, 0.045, 0.04, 0.8), 0.25, 0.0],
	"ice": [Color(0.78, 0.9, 1.0, 0.7), 0.08, 0.0], "sand": [Color(0.8, 0.69, 0.45, 0.95), 1.0, 0.0],
} ## cor, aspereza, altura da corda


static func show(world_view: Node3D, near: Array) -> void:
	var old := world_view.get_node_or_null("SnareMarks")
	if old != null:
		if old.get_meta("near", []) == near:
			return
		old.name = "Gone"
		old.queue_free()
	if near.is_empty():
		return
	var root := Node3D.new()
	root.name = "SnareMarks"
	root.set_meta("near", near)
	world_view.add_child(root)
	for snare: Dictionary in near:
		var look: Array = LOOKS.get(String(snare.get("kind", "")), LOOKS.sand)
		var spot := Grid.to_world(Vector2i(int(snare.get("x", 0)), int(snare.get("y", 0))))
		root.add_child(_rope(spot, look) if String(snare.get("kind", "")) == "rope" else _patch(spot, look))


static func _painted(look: Array) -> StandardMaterial3D:
	var paint := StandardMaterial3D.new()
	paint.albedo_color = look[0]
	paint.roughness = look[1]
	if look[0].a < 1.0:
		paint.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	return paint


## A corda à altura da canela, com um toco em cada ponta, nos dois sentidos: ela pega quem vem de qualquer lado.
static func _rope(spot: Vector3, look: Array) -> Node3D:
	var node := Node3D.new()
	node.position = spot
	var high := Grid.units(0.3)
	for turned in [0.0, PI / 2.0]:
		var line := MeshInstance3D.new()
		var tube := CylinderMesh.new()
		tube.top_radius = Grid.units(0.012)
		tube.bottom_radius = tube.top_radius
		tube.height = WIDE
		tube.radial_segments = 6
		tube.rings = 1
		tube.material = _painted(look)
		line.mesh = tube
		line.position.y = high
		line.basis = Basis(Vector3.UP, turned) * Basis(Vector3.RIGHT, PI / 2.0)
		node.add_child(line)
		for side in [-1.0, 1.0]:
			var stake := MeshInstance3D.new()
			var wood := CylinderMesh.new()
			wood.top_radius = Grid.units(0.03)
			wood.bottom_radius = Grid.units(0.02)
			wood.height = Grid.units(0.4)
			wood.radial_segments = 6
			wood.rings = 1
			wood.material = _painted([Color("6b4a2f"), 1.0])
			stake.mesh = wood
			stake.position = Basis(Vector3.UP, turned) * Vector3(0, 0, side * WIDE / 2.0) + Vector3(0, wood.height / 2.0, 0)
			node.add_child(stake)
	return node


## A mancha no chão: contorno irregular, próprio do lugar, que se desfaz na beira.
static func _patch(spot: Vector3, look: Array) -> MeshInstance3D:
	var draw := SurfaceTool.new()
	draw.begin(Mesh.PRIMITIVE_TRIANGLES)
	draw.set_normal(Vector3.UP)
	var born := hash(Vector2i(floori(spot.x), floori(spot.z))) % 628 / 100.0
	var ring := func(i: int, share: float) -> Vector3:
		var turn := TAU * i / EDGES
		return Vector3(cos(turn), 0, sin(turn)) * WIDE / 2.0 * share * (0.86 + 0.09 * sin(turn * 3.0 + born) + 0.06 * sin(turn * 7.0 - born * 2.0))
	var whole := Color(look[0])
	var gone := Color(whole, 0.0)
	for i in EDGES:
		var core := [ring.call(i, 0.78), ring.call(i + 1, 0.78)]
		var rim := [ring.call(i, 1.0), ring.call(i + 1, 1.0)]
		for corner: Array in [[Vector3.ZERO, whole], [core[0], whole], [core[1], whole], [core[0], whole], [rim[0], gone], [rim[1], gone], [core[0], whole], [rim[1], gone], [core[1], whole]]:
			draw.set_color(corner[1])
			draw.add_vertex(corner[0])
	var paint := _painted([Color.WHITE, look[1]])
	paint.vertex_color_use_as_albedo = true
	paint.vertex_color_is_srgb = true
	paint.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	paint.cull_mode = BaseMaterial3D.CULL_DISABLED
	draw.set_material(paint)
	var patch := MeshInstance3D.new()
	patch.mesh = draw.commit()
	patch.position = spot + Vector3(0, Grid.units(0.04), 0)
	return patch
