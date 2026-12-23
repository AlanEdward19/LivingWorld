extends "res://tests/test_base.gd"
## #965: a janela da divisa só some onde o prédio colado a cobre (parede, empena, telhado): a do andar de cima fica quando ele é mais baixo,
## por fora e por dentro. Quem diz se está coberta é o desenho do vizinho, triângulo por triângulo (`Walls._covered`).

const Walls := preload("res://tests/test_shared_wall_window_913.gd")
const Towns := preload("res://tests/test_party_walls_845.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")


## As medidas que o motor diz (`WorldScale`): com as de antes dele, ou com as que outro teste deixou, a janela do andar de cima não cabe na
## parede e só existiria na empena. Devolve as de agora, para `Grid.use_scale` no fim.
static func _engine_scale() -> Dictionary:
	var before := {"cellMeters": Grid.cell_meters, "floorMeters": Grid.floor_meters, "windowSillMeters": Grid.window_sill_meters,
		"windowMeters": Grid.window_meters, "doorMeters": Grid.door_meters, "doorWidthMeters": Grid.door_width_meters}
	Grid.use_scale({"cellMeters": 1.5, "floorMeters": 3.0, "windowSillMeters": 1.0, "windowMeters": 1.0, "doorMeters": 2.0, "doorWidthMeters": 0.9})
	return before


## Uma casa 8x5 de dois andares que, sozinha, tem janela nos dois no lado de baixo (0, 1), onde a vizinha vai encostar: a primeira que o
## desenho diz que serve (a forma do telhado e o sorteio das janelas mudam com o id e com o lugar).
func _home() -> Dictionary:
	var tried := ""
	for x in 12:
		for id in range(1, 9):
			var info := Towns._house(id, Vector2i(x, 0), Vector2i(8, 5), 2, Vector2i(0, -1))
			var renderer := _pieces(Towns._store([info]))
			var seen := _facade(renderer, info)
			if tried == "":
				tried = "%s" % [renderer.nodes[id].get_meta("windows").map(func(w: Node3D) -> Vector3: return w.position)]
			renderer.free()
			if _on(seen, Vector2i(0, 1), 0).size() > 0 and _on(seen, Vector2i(0, 1), 1).size() > 0:
				return info
	check(false, "nenhuma casa com janela nos dois andares; a primeira tem as janelas em %s" % tried)
	return Towns._house(1, Vector2i.ZERO, Vector2i(8, 5), 2, Vector2i(0, -1))


## A cidade desenhada peça a peça (cada janela é um nó).
func _pieces(store: RefCounted) -> Node3D:
	var renderer := BuildingRenderer.new()
	renderer.merged = false
	tree.root.add_child(renderer)
	renderer.rebuild(store)
	return renderer


## Onde a fachada tem janela: [andar, célula, lado] -> true, nas mesmas chaves de `_windows`.
static func _facade(renderer: Node3D, info: Dictionary) -> Dictionary:
	var cells := {}
	for entry in info.footprint:
		cells[info.cell + entry.cell] = true
	var out := {}
	for window in renderer.nodes[info.id].get_meta("windows", []):
		if not is_instance_valid(window):
			continue
		var at: Vector3 = window.position
		var level := floori((at.y - Grid.units(Grid.window_sill_meters)) / Grid.floor_height())
		var thin_x: bool = window.mesh.size.x < window.mesh.size.z
		var after := Vector2i(roundi(at.x), floori(at.z)) if thin_x else Vector2i(floori(at.x), roundi(at.z))
		var step := Vector2i(1, 0) if thin_x else Vector2i(0, 1)
		if cells.has(after - step):
			out[["Floor_%d" % level, after - step, step]] = true
		else:
			out[["Floor_%d" % level, after, -step]] = true
	return out


static func _on(windows: Dictionary, side: Vector2i, level := -1) -> Array:
	var out: Array = windows.keys().filter(func(at: Array) -> bool: return at[2] == side and (level < 0 or at[0] == "Floor_%d" % level))
	out.sort()
	return out


## O teste do #913, com o palco da casa vista de dentro.
func _inside() -> RefCounted:
	var walls := Walls.new()
	walls.tree = tree
	return walls


func test_the_upper_window_stays_above_a_lower_neighbour_outside_and_inside() -> void:
	var scale := _engine_scale()
	NpcLook.set_era("medieval")
	var mine := _home()
	var lot: Vector2i = mine.cell
	var side := Vector2i(0, 1)
	var walls := _inside()
	var lone_store := Towns._store([mine])
	var lone := _pieces(lone_store)
	var free := _facade(lone, mine)
	var above := _on(free, side, 1)
	check(above.size() > 0 and _on(free, side, 0).size() > 0, "sozinha, tem janela nos dois andares desse lado (%s)" % [_on(free, side)])
	lone.free()
	for floors: int in [1, 2, 3]:
		var store := Towns._store([mine, Towns._house(mine.id + 10, lot + Vector2i(0, 5), Vector2i(8, 5), floors, side)])
		var renderer := _pieces(store)
		var stage: Control = walls._stage(renderer, store)
		var label := "vizinha de %d andar(es), a casa tem 2" % floors
		var expected := above if floors == 1 else []
		eq(_on(_facade(renderer, mine), side), expected, "por fora, %s:" % label)
		eq(_on(walls._windows(stage, mine), side), expected, "por dentro, %s:" % label)
		for other: Vector2i in [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, -1)]:
			eq(_on(_facade(renderer, mine), other), _on(free, other), "os outros lados não mudam, %s:" % label)
		stage.free()
		renderer.free()
	Grid.use_scale(scale)


## Vilas inteiras, dos dois períodos (todas as formas de telhado, empena para a divisa, plantas em L): nenhuma janela coberta fica e
## nenhuma livre some. Por fora e por dentro dão o mesmo, menos no sótão, onde a fachada já seguia a empena da própria casa.
func test_only_the_windows_the_neighbour_covers_go_in_whole_towns() -> void:
	var scale := _engine_scale()
	var walls := _inside()
	for era: String in ["medieval", "modern"]:
		NpcLook.set_era(era)
		var store := Towns._town(965, 3, 6, true)
		var drawn := BuildingRenderer.new()
		tree.root.add_child(drawn)
		drawn.rebuild(store)
		var pieces := _pieces(store)
		var alone: Control = walls._stage(null)
		var beside: Control = walls._stage(pieces, store)
		var gone := 0
		var kept := 0
		var faults: Array[String] = []
		for id in store.buildings:
			var info: Dictionary = store.buildings[id]
			if not info.has("walls"):
				continue
			var owners: Dictionary = walls._owners(store, id)
			var all: Dictionary = walls._windows(alone, info)
			var inside: Dictionary = walls._windows(beside, info)
			var single := _pieces(Towns._store([info], {id: store.building_states[id]}))
			var outside := _facade(pieces, info)
			var bare := _facade(single, info)
			single.free()
			for pair: Array in [["dentro", all, inside], ["fora", bare, outside]]:
				for at in pair[1]:
					var other: int = owners.get(at[1] + at[2], -1)
					var covered: bool = other >= 0 and Walls._covered(drawn, other, int(String(at[0]).get_slice("_", 1)), at[1], at[2])
					gone += int(covered)
					kept += int(other >= 0 and not covered)
					if pair[2].has(at) == covered:
						faults.append("%d por %s em %s, vizinho %d: %s" % [id, pair[0], at, other, "coberta e ficou" if covered else "livre e sumiu"])
				for at in pair[2]:
					if not pair[1].has(at):
						faults.append("%d por %s em %s: janela que a casa sozinha não tem" % [id, pair[0], at])
		print("#965 %s: na divisa, %d janelas cobertas e %d livres" % [era, gone, kept])
		check(faults.is_empty(), "%s: %d janelas erradas: %s" % [era, faults.size(), "; ".join(faults.slice(0, 5))])
		check(gone > 20 and kept > 20, "%s: há janelas cobertas e livres na divisa (%d e %d)" % [era, gone, kept])
		for node: Node in [drawn, pieces, alone, beside]:
			node.free()
	NpcLook.set_era("medieval")
	Grid.use_scale(scale)


## A vizinha ganha andares na mesma planta: só quem perde a janela se refaz; volta ao que era, a janela também.
func test_a_neighbour_that_grows_takes_the_window_and_only_that_house_is_redrawn() -> void:
	var scale := _engine_scale()
	NpcLook.set_era("medieval")
	var mine := _home()
	var lot: Vector2i = mine.cell
	var low := Towns._house(mine.id + 10, lot + Vector2i(0, 5), Vector2i(8, 5), 1, Vector2i(0, 1))
	var hut := Towns._house(900, lot + Vector2i(0, 10), Vector2i(8, 4), 1, Vector2i(0, 1))
	var store := Towns._store([mine, low, hut])
	var renderer := _pieces(store)
	var before := _facade(renderer, mine)
	check(_on(before, Vector2i(0, 1), 1).size() > 0, "a vizinha é baixa: a casa tem janela no andar de cima desse lado")
	var nodes := [renderer.nodes[mine.id], renderer.nodes[hut.id]]
	var tall := low.duplicate(true)
	tall.floors = 3
	store.buildings[low.id] = tall
	renderer.upsert(tall, store.building_states[low.id])
	renderer.step()
	eq(_on(_facade(renderer, mine), Vector2i(0, 1)), [], "a vizinha cresceu: parede cega")
	check(not is_same(renderer.nodes[mine.id], nodes[0]), "a casa se refez")
	check(is_same(renderer.nodes[hut.id], nodes[1]), "a baixa do outro lado não perde nem ganha janela: fica como está")
	store.buildings[low.id] = low
	renderer.upsert(low, store.building_states[low.id])
	renderer.step()
	eq(_facade(renderer, mine), before, "a vizinha voltou a ser baixa: as janelas voltam")
	renderer.free()
	Grid.use_scale(scale)


## O custo que a #965 pede, sem limite de tempo aqui (a máquina do CI varia): a cidade de 608 prédios desenhada do zero.
func test_a_whole_city_is_drawn_and_its_cost_is_printed() -> void:
	var scale := _engine_scale()
	NpcLook.set_era("medieval")
	var store := Towns._town(913, 38, 8, true)
	var spent: Array[float] = []
	for turn in 5:
		var renderer := BuildingRenderer.new()
		tree.root.add_child(renderer)
		var started := Time.get_ticks_usec()
		renderer.rebuild(store)
		while renderer.pending_count() > 0:
			renderer.step()
		spent.append((Time.get_ticks_usec() - started) / 1000.0)
		eq(renderer.nodes.size(), store.buildings.size(), "a cidade inteira")
		renderer.free()
	spent.sort()
	print("#965: %d prédios desenhados em %.0f ms (mediana de 5; de %.0f a %.0f), %.2f ms por prédio" % [store.buildings.size(), spent[2], spent[0], spent[4], spent[2] / store.buildings.size()])
	Grid.use_scale(scale)
