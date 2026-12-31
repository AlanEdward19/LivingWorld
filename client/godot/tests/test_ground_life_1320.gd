extends "res://tests/test_base.gd"
## #1320 etapa 5: capim e miudezas por terreno, estação e uso do chão; pegada, poeira e respingo pelo material; o que o vento leva.

const Cover := preload("res://Scenes/render/ground_cover.gd")
const Footprints := preload("res://Scenes/render/footprints.gd")
const Drifting := preload("res://Scenes/render/drifting.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")


class Land:
	var store := self
	var terrain := {}
	var rivers := {}
	var water ## só no teste da fonte
	var ground_mesh := MeshInstance3D.new()
	func shown_color(_c: Vector2i) -> Color: return Color(0.3, 0.5, 0.2)
	func season_signature(climate: Dictionary) -> String: return str(climate)


class Walker extends Node3D:
	var phase := 0.0
	func step_state() -> Array: return [phase, 1.0, 0.5]


func _land(kind: int) -> Land:
	var out := Land.new()
	for x in range(-24, 24):
		for y in range(-24, 24):
			out.terrain[Vector2i(x, y)] = kind
	return out


func _count(land: Land, climate := {}, taken := Callable()) -> Array:
	var cover := Cover.new()
	cover.terrain = land
	cover.taken = taken
	cover._climate = climate
	var grass: Array = []
	var bits: Array = []
	for x in 20:
		for y in 20:
			cover.plant(Vector2i(x, y), grass, bits)
	cover.free()
	land.ground_mesh.free()
	return [grass.size(), bits.size(), grass]


func test_each_ground_grows_its_own() -> void:
	Levels.restore({})
	var meadow := _count(_land(1))
	var stone := _count(_land(4))
	check(meadow[0] > 800 and stone[0] == 0, "capim no campo, nada na pedra (%d, %d)" % [meadow[0], stone[0]])
	check(stone[1] > meadow[1], "pedrinha na pedra")
	eq(_count(_land(1), {}, func(_c: Vector2i) -> bool: return true)[0], 0, "rua, lote e prédio ficam limpos")
	eq(_count(_land(1))[2], meadow[2], "a mesma célula tem sempre o mesmo capim")


func test_reeds_and_stones_stay_on_the_river_and_off_the_plaza_spring() -> void:
	Levels.put("cover", 2)
	var land := _land(1)
	for x in range(-24, 24):
		land.rivers[Vector2i(x, -6)] = true
	land.rivers[Vector2i(5, 8)] = true
	land.water = preload("res://Scenes/render/water_renderer.gd").new()
	land.water.rebuild(land.rivers)
	var cover := Cover.new()
	cover.terrain = land
	var counts: Array = []
	for rows in [range(-9, -3), range(5, 12)]:
		var more := {"fern": [], "bush": [], "reed": [], "stone": []}
		for x in range(-24, 24):
			for y in rows:
				cover.grow(Vector2i(x, y), more, [])
		counts.append([more.reed.size(), more.stone.size()])
	check(counts[0][0] > 10 and counts[0][1] > 10, "o rio tem junco e pedra (%s)" % [counts[0]])
	eq(counts[1], [0, 0], "a fonte sozinha fica limpa")
	Levels.restore({})
	var factory := {"fern": [], "bush": [], "reed": [], "stone": []}
	for x in range(-24, 24):
		for y in range(-9, -3):
			cover.grow(Vector2i(x, y), factory, [])
	eq([factory.reed.size(), factory.stone.size()], [0, 0], "de fábrica a margem é a do terreno")
	cover.free()
	land.water.free()
	land.ground_mesh.free()


func test_leaves_fall_with_the_engine_foliage() -> void:
	Levels.restore({})
	var full := _count(_land(1), {"weather": {"foliage": {"fraction": 1.0}}})
	var bare := _count(_land(1), {"weather": {"foliage": {"fraction": 0.3}}})
	check(bare[1] > full[1] + 100, "a copa que raleia cobre o chão de folha (%d, %d)" % [full[1], bare[1]])


func test_cover_comes_a_few_rows_a_frame_and_leaves_with_the_zoom() -> void:
	Levels.restore({})
	var cover := Cover.new()
	var land := _land(1)
	cover.terrain = land
	cover.season({}, 0)
	cover.step(Vector3.ZERO, 5.0, Vector2.ZERO)
	eq(cover.get_child_count(), 0, "o plantio se divide: umas fileiras por quadro")
	for i in ceili(float(Cover.CHUNK) / Cover.ROWS) - 1:
		cover.step(Vector3.ZERO, 5.0, Vector2.ZERO)
	eq(cover._chunks.size(), 1, "e o pedaço entra inteiro")
	eq(cover.get_child_count(), 2, "num desenho de capim e um do que é pouco")
	for i in 80:
		cover.season({}, 0)
		cover.step(Vector3.ZERO, 5.0, Vector2.ZERO)
	check(cover.get_child_count() <= 16, "poucos nós: %d" % cover.get_child_count())
	var edge := Cover.REACH - 0.5
	for spot: Vector2 in [Vector2(-edge, 0), Vector2(edge, 0), Vector2(0, -edge), Vector2(0, edge), Vector2(10, 10), Vector2(-10, -10)]:
		check(cover._chunks.has(Vector2i((spot / Cover.CHUNK).floor())), "o alcance está cheio em %s" % spot)
	check(cover._settled, "cheio e parado: nenhuma conta por quadro")
	cover.step(Vector3(20, 0, 0), 5.0, Vector2.ZERO)
	check(not cover._settled, "a vista andou: volta a plantar")
	cover.step(Vector3.ZERO, 5.0, Vector2.ZERO)
	cover.season({}, 0)
	cover.step(Vector3.ZERO, 40.0, Vector2.ZERO)
	eq(cover._chunks.size(), 0, "de longe não há nenhum")
	Levels.put("cover", 0)
	cover.season({}, 0)
	cover.step(Vector3.ZERO, 5.0, Vector2.ZERO)
	eq(cover._chunks.size(), 0, "desligado nas Opções")
	Levels.restore({})
	cover.free()
	land.ground_mesh.free()


func test_a_building_replants_only_the_piece_it_stands_on() -> void:
	Levels.restore({})
	var cover := Cover.new()
	var land := _land(1)
	var taken := {}
	cover.terrain = land
	cover.taken = func(cell: Vector2i) -> bool: return taken.has(cell)
	cover.season({}, 0)
	for i in 120:
		cover.step(Vector3.ZERO, 5.0, Vector2.ZERO)
	check(cover._settled and cover._chunks.size() > 4, "tudo plantado")
	cover.season({}, 1)
	check(cover._settled, "um prédio longe mudou: aqui nada se refaz")
	taken[Vector2i(2, 2)] = true
	cover.season({}, 2)
	eq(cover._chunks.values().filter(func(made: Dictionary) -> bool: return made.old).size(), 1, "só o pedaço da célula nova")
	for i in 20:
		cover.step(Vector3.ZERO, 5.0, Vector2.ZERO)
	check(cover._settled, "e ele se refaz")
	cover.free()
	land.ground_mesh.free()


func test_the_ground_decides_the_mark() -> void:
	eq(Footprints.kind_of("snow", 3, 1), "snow", "neve cobre até a pedra")
	eq(Footprints.kind_of("mud", 0, 1), "mud", "lama na trilha")
	eq(Footprints.kind_of("mud", 3, 1), "wet-hard", "na pedra molhada só respinga")
	eq(Footprints.kind_of("dry", 3, 1), "", "pedra seca não marca")
	eq(Footprints.kind_of("dry", -1, 2), "sand", "areia")
	eq(Footprints.kind_of("dry", -1, 1), "", "capim seco não marca")
	eq(Footprints.kind_of("dry", 1, 1), "dirt", "terra batida")


func test_a_step_leaves_one_print_and_nothing_exists_before_it() -> void:
	Levels.restore({})
	var steps := Footprints.new()
	var who := Walker.new()
	var snow := func(_at: Vector3) -> String: return "snow"
	steps.step(0.1, [], snow, 1.0)
	check(steps.prints == null and not steps.visible, "sem ninguém andando, nenhum nó")
	steps.step(0.1, [who], snow, 1.0)
	who.phase = PI + 0.1
	steps.step(0.1, [who], snow, 1.0)
	check(steps.visible, "o passo aparece")
	eq(steps._next_print, 1, "uma marca")
	steps.step(0.1, [who], snow, 1.0)
	eq(steps._next_print, 1, "a mesma passada não repete")
	who.phase = TAU + 0.1
	steps.step(0.1, [who], func(_at: Vector3) -> String: return "", 1.0)
	eq(steps._next_print, 1, "chão que não marca")
	steps.step(200.0, [], snow, 1.0)
	check(not steps.visible, "velhas, o nó some")
	Levels.restore({})
	steps.free()
	who.free()


func test_wind_carries_leaf_or_dust_only_when_it_can() -> void:
	var autumn := {"weather": {"foliage": {"fraction": 0.5}}}
	eq(Drifting.carried(1.0, "dry", false, autumn), "", "calmaria")
	eq(Drifting.carried(4.0, "dry", false, autumn), "leaf", "folha no outono")
	eq(Drifting.carried(4.0, "dry", true, autumn), "", "chovendo, não")
	eq(Drifting.carried(8.0, "dry", false, {}), "dust", "poeira com vento forte")
	eq(Drifting.carried(8.0, "mud", false, {}), "", "lama não levanta")


func test_the_neighbouring_pieces_share_one_drawing() -> void:
	Levels.restore({})
	var cover := Cover.new()
	var land := _land(1)
	cover.terrain = land
	cover.season({}, 0)
	for i in 200:
		cover.step(Vector3.ZERO, 5.0, Vector2.ZERO)
	check(cover.settled(), "plantado")
	check(cover._groups.size() * 2 <= cover._chunks.size(), "%d desenhos para %d pedaços" % [cover._groups.size(), cover._chunks.size()])
	var drawn := 0
	for group: Node3D in cover._groups.values():
		drawn += (group.get_node("tuft") as MultiMeshInstance3D).multimesh.instance_count
	var planted := 0
	for made: Dictionary in cover._chunks.values():
		planted += (made.tuft as PackedFloat32Array).size() / Cover.STRIDE
	eq(drawn, planted, "nenhuma moita se perde nem se repete na junção")
	for i in 400: # longe: os pedaços de antes saem, com o desenho deles
		cover.step(Vector3(200, 0, 0), 5.0, Vector2.ZERO)
	check(cover._groups.size() <= 4 + cover._chunks.size() / 2, "o que ficou para trás sai: %d" % cover._groups.size())
	cover.free()
	land.ground_mesh.free()


func test_the_list_for_the_card_keeps_place_colours_and_sway() -> void:
	var at := Transform3D(Basis(Vector3.UP, 0.7).scaled_local(Vector3(2, 1, 3)), Vector3(4, 5, 6))
	var list := Cover.packed([[at, Color(0.1, 0.2, 0.3), Color(0.4, 0.5, 0.6), 0.75]])
	eq(list.size(), Cover.STRIDE)
	for row in 3:
		eq(Vector4(list[row * 4], list[row * 4 + 1], list[row * 4 + 2], list[row * 4 + 3]).is_equal_approx(Vector4(at.basis.x[row], at.basis.y[row], at.basis.z[row], at.origin[row])), true, "linha %d" % row)
	check(is_equal_approx(list[12], 0.1) and is_equal_approx(list[16], 0.4) and is_equal_approx(list[19], 0.75), "cores e balanço")


class Passerby extends Walker:
	var npc_id := 0
	var gaze_at := Vector3.INF


## #1413: o corpo de quem joga é lido a cada 0,1 s e o passo roda por quadro: liberado no meio (troca de escopo, morte, saída da casa),
## a referência guardada não pode chegar ao olhar.
func test_the_body_of_who_plays_freed_between_the_reading_and_the_step_is_no_body() -> void:
	var life: Node3D = load("res://Scenes/render/ground_life.gd").new()
	var other := Passerby.new()
	var body := Passerby.new()
	life.own = body
	eq(life.own, body, "com o corpo em cena, é ele")
	life._near = [other, body]
	life._wait = 100.0 # sem leitura lenta: é a janela entre ela e o passo
	life._at = Vector3.ZERO
	life._zoom = 0.0
	life.cover._idle = true # nada a plantar
	life.steps.visible = false
	life.drift.visible = false
	body.free()
	life.step(0.1, Vector3.ZERO, 0.0, true, 1.0)
	check(life.own == null, "liberado, deixa de ser o corpo de quem joga")
	eq(life._since, 0.0, "o passo foi até o fim, com quem sobrou")
	other.free()
	life.free()
