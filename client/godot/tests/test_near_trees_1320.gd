extends "res://tests/test_base.gd"
## #1320: as árvores de perto (`near_trees.gd`): só perto da vista, só as inteiras, no volume que o motor dá, e nada com o nível "Simples".

const Scenery := preload("res://Scenes/scenery.gd")
const Shapes := preload("res://Scenes/render/tree_shapes.gd")
const Near := preload("res://Scenes/render/near_trees.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const Cover := preload("res://Scenes/render/ground_cover.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const Mirror := preload("res://Scenes/render/planar_mirror.gd")
const Grid := preload("res://Scenes/grid.gd")


func _woods(side: int) -> Scenery:
	var terrain := {}
	for x in side:
		for y in side:
			terrain[Vector2i(x, y)] = 3
	var made := Scenery.new()
	tree.root.add_child(made)
	made.build(terrain, {}, [])
	return made


func test_the_meshes_fit_the_volume_the_engine_gives() -> void:
	eq(Shapes.R, Scenery.CROWN_RADIUS)
	eq(Shapes.H, Scenery.CROWN_HEIGHT)
	eq(Shapes.TRUNK_R, Scenery.TRUNK_RADIUS)
	eq(Shapes.TRUNK_H, Scenery.TRUNK_HEIGHT)
	for mesh: Mesh in [Shapes.far(), Shapes.fir(), Shapes.broad(0), Shapes.broad(1), Shapes.fir(true), Shapes.broad(0, true), Shapes.broad(1, true)]:
		for v: Vector3 in mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]:
			if Vector2(v.x, v.z).length() > Shapes.R * 1.06 or v.y > Shapes.H * 0.501 or v.y < -Shapes.H * 0.58:
				check(false, "ponto %s fora do volume da copa" % v)
				break
	check(Shapes.far().surface_get_array_index_len(0) / 3 <= 48, "a de longe segue barata: é a mata inteira")


func test_only_near_trees_get_the_full_shape_and_the_simple_level_has_none() -> void:
	Levels.restore({})
	var woods := _woods(90)
	woods.look_from(Vector3(5, 0, 5), 3.0)
	var near: Near = woods.near
	check(near.count > 0 and near.count <= Near.MOST[1], "perto=%d" % near.count)
	check(near.reach > 0.0 and near.reach <= Near.REACH[1], "alcance %s" % near.reach)
	eq(woods.trees_near(Vector3(5, 0, 5), near.reach).size(), near.count, "as que a malha de longe recolhe são as que a de perto põe")
	eq((woods.far_materials()[1] as ShaderMaterial).get_shader_parameter("near_at").z, near.reach, "o tronco de longe se recolhe onde há o de perto")
	eq((woods.far_materials()[0] as ShaderMaterial).get_shader_parameter("near_at").z, near.middle, "e a copa de longe, onde há a média")
	eq(woods.shade_material.get_shader_parameter("near_at").z, near.reach, "a sombra barata sai de onde há a boa")
	eq((woods.get_node("Trunks") as MultiMeshInstance3D).cast_shadow, GeometryInstance3D.SHADOW_CASTING_SETTING_OFF, "a copa leva a sombra do tronco junto")
	check(near.middle > near.reach, "a média vai além da de perto")
	eq(near._middle_leaf.get_shader_parameter("near_at").z, near.reach, "e se recolhe dentro dela")
	woods.look_from(Vector3(5, 0, 5), Near.ZOOM_MAX + 1.0)
	eq(near.reach, 0.0, "do alto, todas simples")
	eq((woods.get_node("Trunks") as MultiMeshInstance3D).cast_shadow, GeometryInstance3D.SHADOW_CASTING_SETTING_ON, "e o tronco volta a fazer a dele")
	eq((woods.far_materials()[0] as ShaderMaterial).get_shader_parameter("near_at"), Vector4.ZERO, "e nenhuma falta")
	Levels.put("trees", 0)
	woods.look_from(Vector3(5, 0, 5), 3.0)
	eq(near.reach, 0.0, "nível simples")
	Levels.restore({})
	woods.free()


func test_a_stump_and_a_cut_tree_keep_the_plain_trunk() -> void:
	Levels.restore({})
	var woods := _woods(20)
	woods.look_from(Vector3(5, 0, 5), 3.0)
	woods.near.dirty = false
	var cell: Vector2i = woods._tree_index.keys()[0]
	var i: int = woods._tree_index[cell]
	check(woods.trunk_whole(i), "inteira")
	woods.apply_trees([{"x": cell.x, "y": cell.y, "left": 0, "capacity": 8, "stage": "stump"}])
	check(not woods.trunk_whole(i), "o toco não tem tronco de perto")
	check(woods.near.dirty, "e a lista de perto se refaz")
	woods.free()


func test_what_grows_in_groups_is_always_the_same_and_in_patches() -> void:
	var low := 0
	var high := 0
	for x in 40:
		for y in 40:
			var here := Cover.drift(Vector2i(x, y), 141, 3.5)
			eq(here, Cover.drift(Vector2i(x, y), 141, 3.5))
			check(absf(here - Cover.drift(Vector2i(x + 1, y), 141, 3.5)) < 0.45, "vizinhas parecidas")
			low += int(here < 0.42)
			high += int(here > 0.6)
	check(low > 200 and high > 200, "há clareira (%d) e moita (%d)" % [low, high])


func test_the_mirror_sees_the_ground_cut_at_the_water() -> void:
	Levels.restore({})
	var world := Node3D.new()
	tree.root.add_child(world)
	var eye := Camera3D.new()
	world.add_child(eye)
	eye.position = Vector3(6, 3, 14)
	eye.look_at(Vector3(6, 0, 6))
	var land := MeshInstance3D.new()
	land.mesh = PlaneMesh.new()
	land.material_override = preload("res://Scenes/render/terrain_surface.gd").material()
	world.add_child(land)
	var water := Water.new()
	world.add_child(water)
	var cells := {}
	for x in 5:
		for y in 5:
			cells[Vector2i(x + 4, y + 4)] = true
	water.rebuild(cells)
	water.land = land
	Levels.put("water", 2)
	water.reflect(eye, Environment.new())
	var twin := water.get_node_or_null("MirrorLand")
	check(twin != null and twin.get_child_count() == 1, "o chão cortado existe")
	eq(land.layers & water.mirror.camera.cull_mask, 0, "o espelho não vê o chão inteiro")
	eq(eye.cull_mask & Mirror.LAND_LAYER, 0, "e quem joga não vê o cortado")
	Levels.put("water", 1)
	eq(land.layers, 1, "baixou o nível: o chão volta à camada dele")
	Levels.restore({})
	world.free()


func test_the_water_never_climbs_the_bank() -> void:
	var before := [Grid.hills, Grid.hill_nx, Grid.hill_ny, Grid.hill_top]
	var corners := PackedFloat32Array()
	for y in 9:
		for x in 9:
			corners.append(absf(x - 4.0) * 1.5) # um vale: o rio na coluna do meio
	Grid.use_hills(corners.to_byte_array(), 8, 8)
	var cells := {}
	for y in 8:
		cells[Vector2i(3, y)] = true
		cells[Vector2i(4, y)] = true
	var middle := Water.surface_lift(cells, Vector3(4, 0, 4))
	for x: float in [3.0, 3.5, 4.0, 4.5, 5.0]:
		var here := Water.surface_lift(cells, Vector3(x, 0, 4))
		check(here <= Grid.lift_at(x, 4.0) + 0.0001, "nunca acima da margem")
		check(here <= Grid.lift_at(3.5, 4.5) + 0.0001, "nem acima do leito das células com água (%s)" % here)
	check(middle >= 0.0, "nem abaixo do fundo")
	Grid.hills = before[0]
	Grid.hill_nx = before[1]
	Grid.hill_ny = before[2]
	Grid.hill_top = before[3]


func test_the_crown_that_only_shades_is_light() -> void:
	var shade := Shapes.shade()
	var far := Shapes.far()
	check(shade.surface_get_array_index_len(0) * 1.7 < far.surface_get_array_index_len(0), "bem menos triângulos, já com o tronco")
	var ratio := shade.get_aabb().size / far.get_aabb().size
	check(ratio.x > 0.85 and ratio.x < 1.15, "a mesma largura: %s" % ratio)
	check(is_equal_approx(shade.get_aabb().end.y, far.get_aabb().end.y), "a mesma ponta")
	check(shade.get_aabb().position.y < -Shapes.H * 1.5, "o tronco desce até o chão")
