extends "res://tests/test_base.gd"
## #692 (revisão do #698, item 9): o prédio ferido (`damagePm` do motor) aparece ferido, na medida do dado, sem redesenhar a casa; o inteiro
## não ganha nada; e o entulho não invade o espaço em que as pessoas andam.

const Damage := preload("res://Scenes/power/structure_damage.gd")
const Buildings := preload("res://Scenes/render/building_renderer.gd")
const Parse := preload("res://Store/observable_parse.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")
const Room := preload("res://Scenes/power/power_room.gd")
const Sites := preload("res://tests/test_work_sites.gd")


func _state() -> Dictionary:
	return Parse.building_state({"buildingId": 5, "function": "structure"})


func _hurt(info: Dictionary, pm: int) -> Dictionary:
	info.damage_pm = pm
	return info


func _info(size: Vector2i) -> Dictionary:
	var plan: Array = []
	for y in size.y:
		for x in size.x:
			plan.append({"cell": Vector2i(x, y), "material": 1})
	return {"id": 5, "cell": Vector2i(10, 10), "floors": 2, "type": 0, "footprint": plan, "walls": [], "doors": []}


func test_a_wounded_building_wears_its_wounds_without_being_drawn_again() -> void:
	var town := Buildings.new()
	tree.root.add_child(town)
	var info := _info(Vector2i(4, 3))
	var house := town.upsert(_hurt(info, 0), _state())
	eq(house.get_node_or_null(Damage.NODE), null, "inteiro: nenhuma malha a mais")
	town.restyle(_hurt(info, 300), _state())
	eq(town.nodes[5], house, "o mesmo desenho da casa")
	var wounds: Node = house.get_node(Damage.NODE)
	check(wounds.get_child_count() <= 3, "poucas malhas (%d)" % wounds.get_child_count())
	town.restyle(_hurt(info, 310), _state())
	eq(house.get_node(Damage.NODE), wounds, "o mesmo degrau não refaz nada")
	town.restyle(_hurt(info, 900), _state())
	check((house.get_node(Damage.NODE + "/Rubble") as MeshInstance3D).mesh != null, "mais ferido: mais ferida e entulho")
	town.upsert(_hurt(info, 900), _state())
	check((town.nodes[5] as Node3D).has_node(Damage.NODE), "redesenhada, segue ferida")
	town.restyle(_hurt(info, 0), _state())
	check((town.nodes[5] as Node3D).get_node(Damage.NODE).get_children().all(func(part: Node) -> bool: return part.mesh == null), "consertada: nada a desenhar")
	town.restyle(_hurt(info, 400), _state())
	check((town.nodes[5] as Node3D).get_node(Damage.NODE + "/Wall").mesh != null, "ferida de novo, volta")
	town.free()


## Pelo caminho do jogo: o motor manda `damagePm` no prédio (`livingState.buildings` ao entrar, `buildingUpserts` depois), não no estado dele.
func test_the_damage_the_engine_sends_reaches_the_house_on_screen() -> void:
	var snapshot := Sites.city()
	var marker: Dictionary = Sites.canteiro(1.0, false)
	snapshot.payload.buildings[-1] = marker
	snapshot.payload.livingState.works = []
	var hurt := marker.duplicate(true)
	hurt.damagePm = 300
	snapshot.payload.livingState.buildings = [hurt]
	var app = await Sites.city_app(tree, snapshot)
	var house: Node3D = app.world_view.buildings.nodes[Sites.CANTEIRO]
	eq(int(house.get_meta("damage", 0)), 3, "quem entra vê a casa já ferida")
	app.stream.snapshot_received.emit(snapshot.duplicate(true)) # o canal caiu e voltou: o mesmo retrato de novo
	await tree.process_frame
	await tree.process_frame
	eq(app.world_view.buildings.nodes[Sites.CANTEIRO], house, "o retrato igual não redesenha a casa")
	eq(int(house.get_meta("damage", 0)), 3, "nem a mostra inteira")
	var redrawn := [0]
	app.store.buildings_changed.connect(func(_ids): redrawn[0] += 1)
	for step in [[600, 5], [1000, 8], [0, 0], [120, 1]]:
		var now := marker.duplicate(true)
		if step[0] > 0:
			now.damagePm = step[0]
		app.stream.delta_applied.emit(Sites.delta(11, {"buildingUpserts": [now]}))
		eq(int(house.get_meta("damage", 0)), step[1], "dano %d do motor" % step[0])
	eq(app.world_view.buildings.nodes[Sites.CANTEIRO], house, "a casa é a mesma")
	eq(redrawn[0], 0, "e nem ela, nem o chão, nem os rótulos se refazem por causa da ferida")
	app.free()


## Vale para o que estiver desenhado, seja qual for o feitio do telhado e a altura da parede: se a casa mudar de forma (#540) e a ferida, o sólido
## do corpo em voo ou a borda do fio ficarem para trás, este teste acusa.
func test_the_wounds_and_the_solids_follow_the_house_on_screen() -> void:
	for size in [Vector2i(5, 3), Vector2i(3, 5), Vector2i(4, 4), Vector2i(0, 0)]:
		for id in ([5, 6, 7, 8, 9, 10] if size != Vector2i(0, 0) else [5]):
			var town := Buildings.new()
			town.merged = false
			tree.root.add_child(town)
			var info := _info(size if size != Vector2i(0, 0) else Vector2i(4, 2))
			info.id = id
			if size == Vector2i(0, 0): # planta em L
				info.footprint += [{"cell": Vector2i(0, 2), "material": 1}, {"cell": Vector2i(0, 3), "material": 1}]
			var state := _state()
			state.function = "dwelling"
			var house := town.upsert(_hurt(info, 1000), state)
			var name := "%s #%d" % [size, id]
			var worn: Array = Array((house.get_node(Damage.NODE + "/Roof") as MeshInstance3D).mesh.get_faces())
			var solids: Array = Room.solids_of(house).filter(func(solid: Array) -> bool: return solid[1] == Room.ROOF)
			var tops := 0
			for piece in house.find_children("*", "MeshInstance3D", true, false):
				if house.get_node(Damage.NODE).is_ancestor_of(piece) or piece.mesh is BoxMesh or piece.material_override != _tile_paint(house):
					continue
				for face in Room.slopes(piece.mesh, piece.global_transform):
					for p in face.points:
						tops += 1
						check(worn.any(func(v: Vector3) -> bool: return v.distance_to(p) < 0.03), "%s: a ferida cobre o telhado em %s" % [name, p])
						var high: float = solids.map(func(solid: Array) -> float: return Room._top(solid, p, p) if (solid[0] as AABB).grow(0.01).has_point(p) else -INF).max()
						check(high > p.y - 0.02 and high < p.y + 0.35, "%s: o corpo em voo se mede contra ele em %s (%.2f)" % [name, p, high])
			check(tops > 0, "%s: há telhado desenhado" % name)
			var wall := 0.0
			for piece in house.get_children():
				if piece is MeshInstance3D and piece.mesh is BoxMesh and piece.mesh.size.y > 1.0:
					wall = maxf(wall, (piece.global_transform * piece.get_aabb()).end.y)
			var hurt: AABB = (house.get_node(Damage.NODE + "/Wall") as MeshInstance3D).get_aabb()
			check(wall > 0.0 and absf(hurt.end.y - wall) < 0.05, "%s: a parede ferida vai até onde a parede vai (%.2f de %.2f)" % [name, hurt.end.y, wall])
			town.free()


func _tile_paint(house: Node3D) -> Material:
	return (house.get_node("Roof") as MeshInstance3D).material_override


func test_the_rubble_hugs_the_wall() -> void:
	for size in [Vector2i(5, 3), Vector2i(3, 5)]:
		var town := Buildings.new()
		tree.root.add_child(town)
		var wounds: Node = town.upsert(_hurt(_info(size), 1000), _state()).get_node(Damage.NODE)
		var plan := Rect2(Vector2(10, 10), Vector2(size))
		var far := 0.0
		var high := 0.0
		for v in (wounds.get_node("Rubble") as MeshInstance3D).mesh.get_faces():
			far = maxf(far, maxf(maxf(plan.position.x - v.x, v.x - plan.end.x), maxf(plan.position.y - v.z, v.z - plan.end.y)))
			high = maxf(high, v.y)
		check(far < PlayerBody.RADIUS * 0.75, "%s: rente à parede (%.2f)" % [size, far])
		check(high < 0.12, "%s: baixo (%.2f)" % [size, high])
		town.free()


## Revisão do #698, D6 e a junção com o #699 (que guarda as peças do prédio): ferida nova, degrau trocado e conserto com a casa aberta, em raio-x ou
## recortada na frente do corpo ficam sempre tão translúcidos quanto ela.
func test_wounds_are_as_see_through_as_the_house_they_are_on() -> void:
	var town := Buildings.new()
	tree.root.add_child(town)
	var info := _info(Vector2i(4, 3))
	var house := town.upsert(_hurt(info, 0), _state())
	town.set_opened({5: true})
	for pm in [300, 900, 0, 1000]:
		town.restyle(_hurt(info, pm), _state())
		var roof: MeshInstance3D = house.get_node(Damage.NODE + "/Roof")
		check(roof.mesh == null if pm == 0 else roof.transparency >= 0.9, "casa aberta, dano %d: o telhado ferido não tapa quem está dentro" % pm)
	town.set_opened({})
	check(house.get_node(Damage.NODE + "/Roof").transparency < 0.01, "fechada: volta")
	town.set_xray(true)
	town.restyle(_hurt(info, 0), _state())
	town.restyle(_hurt(info, 500), _state())
	for piece in house.get_node(Damage.NODE).get_children():
		check(piece.transparency > 0.3, "raio-x: %s translúcida" % piece.name)
	town.set_xray(false)
	town.set_faded({5: true})
	var from := Vector3(12, 1, 6)
	for step in [[500, 11.5], [900, 11.6], [200, 11.7], [0, 11.8], [1000, 11.9]]:
		town.restyle(_hurt(info, step[0]), _state())
		town.set_cover_segment(from, Vector3(step[1], 1, 17))
		if step[0] > 0:
			check(house.get_node(Damage.NODE + "/Wall").transparency > 0.5, "recortada na frente do corpo, dano %d: a parede ferida some com a parede" % step[0])
	town.free()


## A mesma casa com o mesmo dano tem sempre as mesmas feridas; outra casa, outras.
func test_the_same_house_always_has_the_same_wounds() -> void:
	var seen: Array = []
	for id in [5, 5, 6]:
		var town := Buildings.new()
		tree.root.add_child(town)
		var info := _info(Vector2i(3, 3))
		info.id = id
		var house := town.upsert(_hurt(info, 800), _state())
		seen.append((house.get_node(Damage.NODE + "/Rubble") as MeshInstance3D).mesh.get_faces())
		town.free()
	eq(seen[0], seen[1], "a mesma")
	check(seen[0] != seen[2], "a outra é outra")
