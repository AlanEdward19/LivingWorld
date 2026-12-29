extends RefCounted
## #1320: o aquecimento dos efeitos do mundo vivo (ver `prewarm.gd`): cada programa aparece uma vez atrás da tela de entrada, com a malha
## que usa no jogo, para o primeiro capim, a primeira pegada, o primeiro feixe ou o primeiro borrão não travarem o quadro. Um por quadro.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Leaf := preload("res://Scenes/render/leaf_material.gd")
const Bark := preload("res://Scenes/render/bark_material.gd")
const Shapes := preload("res://Scenes/render/tree_shapes.gd")
const Cover := preload("res://Scenes/render/ground_cover.gd")
const Footprints := preload("res://Scenes/render/footprints.gd")
const Drifting := preload("res://Scenes/render/drifting.gd")
const Shards := preload("res://Scenes/render/shards.gd")
const Shafts := preload("res://Scenes/render/light_shafts.gd")
const StreetLights := preload("res://Scenes/render/street_lights.gd")
const Lens := preload("res://Scenes/render/lens.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")


static func steps(holder: Node3D) -> Array[Callable]:
	var out: Array[Callable] = []
	out.append(func(): _piece(holder, _cone(), Leaf.make()))
	out.append(func(): _piece(holder, Shapes.shade(), Leaf.shade(0.9)))
	out.append(func():
		var water := Water.new()
		_piece(holder, PlaneMesh.new(), water._water_material({}))
		water.free())
	if Levels.on("trees"): # cada malha leva uns milissegundos para nascer: todas no primeiro quadro na mata eram um tranco de 0,1 s
		for make: Callable in [Shapes.fir, Shapes.broad.bind(0), Shapes.broad.bind(1)]:
			out.append(func(): _piece(holder, make.call(), Leaf.make(true)))
		for boughs: bool in [false, true]:
			out.append(func(): _piece(holder, Shapes.trunk(boughs), Bark.make()))
		for make: Callable in [Shapes.fir.bind(true), Shapes.broad.bind(0, true), Shapes.broad.bind(1, true)]:
			out.append(func(): _piece(holder, make.call(), Leaf.make()))
	if Levels.on("cover"):
		out.append(func():
			var cover := Cover.new()
			cover.material.set_shader_parameter("center", holder.global_position)
			for mesh: Mesh in [Cover.tuft(), Cover.bit(), Cover.fern(), Cover.bush(), Cover.reed(), Cover.stone()]:
				holder.add_child(cover._multi(mesh, [[Transform3D(), Color.GREEN, Color.GREEN, 1.0]]))
			cover.free())
		out.append(func():
			var drift := Drifting.new()
			holder.add_child(drift)
			drift.step(0.01, holder.global_position, holder.global_position.y, Vector2.RIGHT, "leaf"))
	if Levels.on("steps"):
		out.append(func():
			var steps := Footprints.new()
			steps.top_level = true
			holder.add_child(steps)
			steps.puff(holder.global_position, 1, 0.2))
	if Levels.on("shards"):
		out.append(func():
			var shards := Shards.new()
			shards.top_level = true
			holder.add_child(shards)
			shards.burst(holder.global_position, Vector3.UP, Color.GRAY, 0.05, 2, Vector3.ZERO, holder.global_position.y))
	if Levels.on("rays"):
		out.append(func():
			var beam := Shafts.new()
			holder.add_child(beam)
			beam.through_windows([[Vector3.ZERO, Vector3.RIGHT, 0.2, 0.2]], Vector3(0.8, 0.5, 0.0))
			beam.shine(0.01, Color.WHITE))
		out.append(func():
			var quad := QuadMesh.new()
			quad.size = Vector2.ONE * 0.1
			_piece(holder, quad, StreetLights._halo_material()))
	if Levels.on("lamps"): # a primeira luz de verdade muda o programa de tudo o que ela toca
		out.append(func():
			var light := OmniLight3D.new()
			light.omni_range = 0.5
			light.light_energy = 0.01
			holder.add_child(light))
	if Levels.on("blur"):
		out.append(func():
			var quad := QuadMesh.new()
			quad.size = Vector2(2, 2)
			_piece(holder, quad, Lens.material()))
	return out


static func _piece(holder: Node3D, mesh: Mesh, material: Material) -> void:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	node.material_override = material
	node.scale = Vector3.ONE * 0.2
	node.position = Vector3(-1.4, 0.4, 0)
	holder.add_child(node)


static func _cone() -> Mesh:
	var cone := CylinderMesh.new()
	cone.top_radius = 0.0
	cone.radial_segments = 8
	cone.rings = 0
	return cone
