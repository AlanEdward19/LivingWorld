extends "res://tests/test_base.gd"
## #450/#451: chão contínuo (sem xadrez, degradê entre tipos, estação sem refazer malha) e água contínua (malha conexa, contorno sem
## escada, só onde o motor diz que há água).

const TerrainRenderer := preload("res://Scenes/render/terrain_renderer.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Palette := preload("res://Scenes/render/palette.gd")


func _store(terrain: Dictionary, rivers: Dictionary = {}, climate: Dictionary = {}) -> Dictionary:
	return {"terrain": terrain, "rivers": rivers, "cities": {}, "terrain_rev": 1, "map_size": Vector2i(20, 20), "climate": climate}


func _field(size: int, id_of: Callable) -> Dictionary:
	var terrain := {}
	for x in size:
		for y in size:
			terrain[Vector2i(x, y)] = id_of.call(x, y)
	return terrain


func _renderer(store: Dictionary) -> TerrainRenderer:
	var renderer := TerrainRenderer.new()
	tree.root.add_child(renderer)
	renderer.rebuild(store)
	return renderer


func test_same_terrain_has_no_seam_and_a_type_change_is_a_gradient() -> void:
	var renderer := _renderer(_store(_field(12, func(x, _y): return 1 if x < 6 else 4)))
	# duas células vizinhas do mesmo tipo: os cantos de uma e de outra têm a mesma cor (o xadrez por hash acabou)
	var a := renderer.corner_color(Vector2i(2, 3))
	for corner in [Vector2i(3, 3), Vector2i(2, 4), Vector2i(3, 4), Vector2i(4, 4), Vector2i(4, 3), Vector2i(1, 2)]:
		eq(renderer.corner_color(corner), a, "mesmo tipo, mesma cor no canto %s" % corner)
	var grass: Color = Palette.earthy(TerrainRenderer.TERRAIN_COLORS[0])
	check(a.is_equal_approx(Color(grass.r, grass.g, grass.b, 1.0)), "a cor é a do tipo do motor na paleta (#452), sem sombreado por célula")
	# grama (x < 6) para rocha (x >= 6): ao longo de uma linha de cantos a cor muda sem voltar e passa por um meio-termo
	var row: Array = []
	for x in range(0, 13):
		row.append(renderer.corner_color(Vector2i(x, 5)))
	var between := 0
	for x in range(1, row.size()):
		for channel in 3:
			var step: float = row[x][channel] - row[x - 1][channel]
			var total: float = row[12][channel] - row[0][channel]
			check(step * total >= -0.0001, "canal %d monotônico no canto %d" % [channel, x])
		var c: Color = row[x]
		if not c.is_equal_approx(row[0]) and not c.is_equal_approx(row[12]):
			between += 1
	check(between >= 1, "a troca de tipo tem pelo menos um canto intermediário (degradê de 1 a 2 células), veio %d" % between)
	eq(renderer.terrain_root.find_children("*", "MeshInstance3D", true, false).filter(func(m): return m.name == "Ground").size(), 1,
		"o chão inteiro é uma malha só (um draw call)")
	eq(renderer.ground_mesh.cast_shadow, GeometryInstance3D.SHADOW_CASTING_SETTING_OFF, "#214: o plano não vai ao mapa da sombra")
	renderer.queue_free()


## #214: o chão liso de uma cor só vira leque; a área coberta, a cor e a face são as de antes, nenhum canto da beira do quadrado some (sem fenda), e perto da
## água e da troca de cor fica célula a célula.
func test_plain_ground_is_drawn_with_fewer_triangles_and_no_crack() -> void:
	var rivers := {}
	for y in 40:
		rivers[Vector2i(20, y)] = true
	rivers[Vector2i(21, 12)] = true # com quina e diagonal trocada
	rivers[Vector2i(22, 13)] = true
	var data := Surface.build(_field(40, func(x, _y): return 1 if x < 31 else 2), rivers, TerrainRenderer.TERRAIN_COLORS)
	var less := Surface.fans(data)
	check(less.size() < data.indices.size() * 0.7, "menos triângulos: %d de %d" % [less.size() / 3, data.indices.size() / 3])
	var nx: int = data.nx
	var spot := func(i: int) -> Vector2:
		if i < nx * int(data.ny):
			return Vector2(i % nx, i / nx)
		return Vector2(data.centers.find_key(i)) + Vector2(0.5, 0.5)
	var area := 0.0
	var sides := {} # aresta -> quantos triângulos a usam
	for n in range(0, less.size(), 3):
		var p: Array = [spot.call(less[n]), spot.call(less[n + 1]), spot.call(less[n + 2])]
		var turn: float = (p[1] - p[0]).cross(p[2] - p[0])
		check(turn > 0.0, "a face olha para cima")
		area += turn / 2.0
		for k in 3:
			var a := less[n + k]
			var b := less[n + (k + 1) % 3]
			var side := Vector2i(mini(a, b), maxi(a, b))
			sides[side] = int(sides.get(side, 0)) + 1
		if (p[0] as Vector2).distance_to(p[1]) > 1.5 or (p[0] as Vector2).distance_to(p[2]) > 1.5:
			for k in 3:
				check(data.heights[less[n + k]] == 0.0 and data.colors[less[n + k]].is_equal_approx(data.colors[less[n]]), "o leque é liso e de uma cor")
	check(is_equal_approx(area, 1600.0), "o mapa inteiro coberto, uma vez só: %.3f" % area)
	for side: Vector2i in sides: # sem fenda: toda aresta é de dois triângulos, menos a beira do mapa
		var a: Vector2 = spot.call(side.x)
		var b: Vector2 = spot.call(side.y)
		var rim := (a.x == b.x and a.x in [0.0, 40.0]) or (a.y == b.y and a.y in [0.0, 40.0])
		eq(sides[side], 1 if rim else 2, "a aresta %s-%s" % [a, b])
	var holed := _field(40, func(_x, _y): return 1)
	holed.erase(Vector2i(5, 5))
	var broken := Surface.build(holed, {}, TerrainRenderer.TERRAIN_COLORS)
	eq(Surface.fans(broken), broken.indices, "com célula faltando, nada muda")


func test_season_recolors_with_uniforms_without_rebuilding_the_mesh() -> void:
	var renderer := _renderer(_store(_field(8, func(_x, _y): return 1), {Vector2i(3, 3): true}))
	var nodes := renderer.terrain_root.find_children("*", "", true, false).size()
	var mesh_rid: RID = renderer.ground_mesh.mesh.get_rid()
	var summer := renderer.shown_color(Vector2i(1, 1))
	renderer.apply_season({"season_key": "winter", "temperature": -3.0, "weather": {"ground": "snow", "snow_cm": 12.0}})
	eq(renderer.terrain_root.find_children("*", "", true, false).size(), nodes, "a estação não cria nem apaga nó")
	eq(renderer.ground_mesh.mesh.get_rid(), mesh_rid, "a mesma malha (nada refeito)")
	check(renderer.shown_color(Vector2i(1, 1)).get_luminance() > summer.get_luminance() + 0.2, "a neve do motor cobre o chão")
	eq(renderer.ground_material.get_shader_parameter("tint_scale"), renderer.tint[0], "o uniforme leva a estação")
	renderer.queue_free()


func test_season_tint_matches_the_palette_for_every_ground() -> void:
	var climates := [
		{"season_key": "spring", "temperature": 15.0},
		{"season_key": "summer", "temperature": 30.0, "drought": true},
		{"season_key": "autumn", "temperature": 8.0, "weather": {"ground": "mud", "frost": true}},
		{"season_key": "winter", "temperature": -5.0, "weather": {"ground": "frozen"}},
		{"season_key": "winter", "temperature": -5.0, "weather": {"ground": "snow", "snow_cm": 4.0}},
		{"season_key": "summer", "temperature": 20.0, "weather": {"ground": "heavy-mud"}},
	]
	for climate in climates:
		var tint := Surface.season_tint(climate)
		for base in TerrainRenderer.TERRAIN_COLORS:
			var want := Season.ground(base, climate)
			var earth := Palette.earthy(base)
			var got := Surface.shown(Color(earth.r, earth.g, earth.b, 1.0), tint)
			check(got.is_equal_approx(Color(want.r, want.g, want.b)), "%s: %s esperado %s" % [climate, got, want])


func _diagonal() -> Dictionary:
	var rivers := {}
	for i in range(2, 14):
		rivers[Vector2i(i, i)] = true
	return rivers


func test_a_diagonal_river_is_one_piece_without_stairs() -> void:
	var rivers := _diagonal()
	var data := Water.build(rivers)
	eq(Water.pieces(data), 1, "o rio em diagonal é um trecho só")
	# contorno: as arestas de borda (usadas por um triângulo só); no meio do rio, a distância ao eixo quase não varia (a escada de
	# células variaria 0,7 célula: do canto de fora ao canto em comum)
	var uses := {}
	var indices: PackedInt32Array = data.indices
	for t in range(0, indices.size(), 3):
		for k in 3:
			var a: int = indices[t + k]
			var b: int = indices[t + (k + 1) % 3]
			var key := Vector2i(mini(a, b), maxi(a, b))
			uses[key] = int(uses.get(key, 0)) + 1
	var spread := Vector2(INF, -INF)
	var corners := 0
	for key in uses:
		if uses[key] != 1:
			continue
		for v in [key.x, key.y]:
			var p: Vector3 = data.vertices[v]
			var along := (p.x + p.z) / 2.0
			if along < 5.0 or along > 11.0:
				continue
			var off := absf(p.x - p.z) / sqrt(2.0)
			spread = Vector2(minf(spread.x, off), maxf(spread.y, off))
			if is_equal_approx(p.x, roundf(p.x)) and is_equal_approx(p.z, roundf(p.z)):
				corners += 1
	check(spread.y - spread.x < 0.3, "a margem acompanha a diagonal (variação %.2f)" % (spread.y - spread.x))
	check(spread.x > 0.25, "o rio não estrangula entre células diagonais (meia largura mínima %.2f)" % spread.x)
	eq(corners, 0, "nenhum vértice de borda num canto de célula (escada)")


func test_water_only_where_the_engine_says() -> void:
	var rivers := _diagonal()
	rivers[Vector2i(18, 4)] = true # uma fonte sozinha
	var data := Water.build(rivers)
	eq(Water.pieces(data), 2, "o rio e a fonte, cada um o seu trecho")
	var indices: PackedInt32Array = data.indices
	for t in range(0, indices.size(), 3):
		var centroid: Vector3 = (data.vertices[indices[t]] + data.vertices[indices[t + 1]] + data.vertices[indices[t + 2]]) / 3.0
		var cell := Vector2i(floori(centroid.x), floori(centroid.z))
		if rivers.has(cell):
			continue
		var wet := 0
		for side in [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]:
			if rivers.has(cell + side):
				wet += 1
		var local := Vector2(centroid.x, centroid.z) - Vector2(cell)
		var to_corner := minf(minf(local.x, 1.0 - local.x) + minf(local.y, 1.0 - local.y), 2.0)
		check(wet >= 2 and to_corner < Water.CHAMFER + 0.5 / Water.SUB, "água fora da célula do motor só no chanfro de canto (tolerância da grade) (%s em %s)" % [centroid, cell])
	eq(Water.build({}).size(), 0, "sem água do motor, nenhuma malha")
	var renderer := _renderer(_store(_field(20, func(_x, _y): return 1)))
	eq(renderer.water.mesh_instance, null, "mundo sem rios: nada de água")
	renderer.queue_free()


func test_water_freezes_when_the_engine_says_frozen_ground() -> void:
	var renderer := _renderer(_store(_field(20, func(_x, _y): return 1), _diagonal()))
	check(renderer.water.mesh_instance != null, "o rio é desenhado")
	var mesh_rid: RID = renderer.water.mesh_instance.mesh.get_rid()
	renderer.apply_season({"season_key": "winter", "temperature": -8.0})
	eq(renderer.water.ice, 0.0, "inverno frio sem chão congelado do motor: água")
	renderer.apply_season({"season_key": "winter", "temperature": -8.0, "weather": {"ground": "frozen"}})
	eq(renderer.water.ice, 1.0, "o motor diz congelado: gelo")
	eq(renderer.water.material.get_shader_parameter("ice_amount"), 1.0, "o gelo é um uniforme")
	eq(renderer.water.mesh_instance.mesh.get_rid(), mesh_rid, "a malha da água fica")
	check(renderer.terrain_root.get_node_or_null("Scenery/Water") == null, "a água saiu da vegetação (quadrados soltos)")
	renderer.queue_free()


## #452: chão e água saem da paleta única; nenhuma cor desenhada passa do teto de saturação, em nenhuma estação.
func test_ground_and_water_stay_within_the_palette() -> void:
	var renderer := _renderer(_store(_field(12, func(x, y): return 1 + (x + y) % 4), _diagonal()))
	for key: String in Water.COLORS:
		var c: Color = renderer.water.material.get_shader_parameter(key)
		check(c.s <= Palette.MAX_SATURATION + 0.001, "água '%s' com saturação %.2f" % [key, c.s])
	for climate in [{}, {"season_key": "spring"}, {"season_key": "autumn"}, {"season_key": "summer", "drought": true}]:
		var tint := Surface.season_tint(climate)
		for cell in [Vector2i(0, 0), Vector2i(3, 5), Vector2i(7, 2)]:
			var shown := Surface.shown(renderer.corner_color(cell), tint)
			check(shown.s <= Palette.MAX_SATURATION + 0.001, "chão %s em %s com saturação %.2f" % [cell, climate, shown.s])
	renderer.queue_free()


func test_the_same_cells_draw_the_same_water_and_ground() -> void:
	var rivers := _diagonal()
	eq(Water.build(rivers), Water.build(rivers.duplicate()), "a água é determinística")
	var terrain := _field(10, func(x, y): return 1 + (x * 3 + y) % 4)
	eq(Surface.build(terrain, rivers, TerrainRenderer.TERRAIN_COLORS), Surface.build(terrain.duplicate(), rivers, TerrainRenderer.TERRAIN_COLORS),
		"o chão é determinístico")
