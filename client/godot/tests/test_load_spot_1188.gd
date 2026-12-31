extends "res://tests/test_base.gd"
## #1188: onde a carga pousa: dentro de casa (paredes, móveis, vizinhos, andar de cima, morro), em volta da cama e da banheira, e parada enquanto a
## câmera gira. E o que o corpo faz com ela nas poses de poder: a peça não entra nele.

const Hold := preload("res://tests/test_grips_1188.gd")
const Use := preload("res://tests/test_use_motion.gd")
const Room := preload("res://tests/test_tool_room.gd")
const Swing := preload("res://tests/test_swing_room.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const LooseProp := preload("res://Scenes/loose/loose_prop.gd")
const Grid := preload("res://Scenes/grid.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const LoadSpot := preload("res://Scenes/load_spot.gd")
const Street := preload("res://tests/test_street_life.gd")
const MAN := {"age": 30, "sex": "Male", "height_cm": 175}
const SPOTS: Array[Vector2i] = [Vector2i(2, 0), Vector2i(0, 2), Vector2i(5, 2), Vector2i(2, 5), Vector2i(0, 0), Vector2i(3, 3)] ## cada parede, um canto e o meio
const FACINGS := [0, 90, 180, 270]

var kit := Hold.new()
var maker := Use.new()


func _give(actor, load: Dictionary) -> void:
	actor.spec = actor.spec.duplicate()
	actor.spec["held"] = {"item_id": 4, "design_id": int(load.id), "pose": "hold"}
	actor.set_held_design(load)
	actor._refresh_held()


func _run(actor, steps: int) -> void:
	for step in steps:
		actor.advance(0.05)


func _piece(id: String) -> Dictionary:
	maker.tree = tree
	return maker._catalog().filter(func(d): return d.id == id)[0]


func _house(info: Dictionary, occupants: Array) -> Node3D:
	NpcActor.frozen = false
	var view := InteriorView.new()
	view.catalog = Use.AssetCatalog.load_default()
	tree.root.add_child(view)
	view.show_interior(info, Vector2i(10, 10), Use.ActionLabels.new(), 3)
	view.set_occupants(occupants)
	return view


func _uses(pose: Array) -> Array: # [peça, uso] do catálogo com uma destas poses
	maker.tree = tree
	var out: Array = []
	for piece: Dictionary in maker._catalog():
		for use: Dictionary in piece.uses:
			if use.get("pose") in pose:
				out.append([piece, use])
	var clothes: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://../../scenarios/catalog/clothes.json"))
	for piece: Dictionary in clothes.Objects:
		for use: Dictionary in piece.get("uses", []):
			if use.get("pose") in pose:
				out.append([piece, use])
	return out


## A planta da carga no mundo, com folga para dentro de 1 cm.
func _plan(actor) -> Rect2:
	var box: AABB = actor._held.global_transform * actor._held.mesh.get_aabb()
	return Rect2(box.position.x, box.position.z, box.size.x, box.size.z).grow(-0.01 / Grid.cell_meters)


func _pieces_of(node: Node3D) -> Array:
	return node.find_children("*", "MeshInstance3D", true, false).filter(func(p) -> bool: return p.mesh != null and p.is_visible_in_tree())


## O que a carga pousada atravessa na casa: parede, outro lado da parede, móvel.
func _crossed(view, actor) -> String:
	var plan := _plan(actor)
	var high: AABB = actor._held.global_transform * actor._held.mesh.get_aabb()
	for wall: AABB in view.wall_boxes():
		if plan.intersects(Rect2(wall.position.x, wall.position.z, wall.size.x, wall.size.z)):
			return "a parede"
	if not Rect2(10, 10, 6, 6).encloses(plan):
		return "para fora da casa"
	for piece in view._pieces:
		for part: MeshInstance3D in _pieces_of(piece.node):
			var box: AABB = part.global_transform * part.mesh.get_aabb()
			if box.end.y - view.global_position.y > 0.05 and high.grow(-0.01).intersects(box):
				return String(part.name)
	return ""


func test_at_home_the_load_goes_down_neither_in_the_wall_nor_in_the_furniture() -> void:
	var loads := kit._loads()
	var seen := {}
	var bad := {}
	for entry: Array in _uses(["sit", "drink", "dress", "sleep", "cuddle", "bathe"]):
		for at in SPOTS:
			for facing: int in FACINGS:
				for name: String in ["caixa grande", "balde (alça)"]:
					var view := _house(Room._room_with(entry[0], at, facing, false), [maker._occupant(1, 1 if entry[1].pose == "sleep" else 5, entry[0].id, entry[1].id)])
					var actor = view.occupant_nodes[1]
					_give(actor, loads[name])
					_run(actor, 30)
					var tag := "%s/%s em %s virada %d, %s" % [entry[0].id, entry[1].pose, at, facing, name]
					var abed: bool = entry[1].pose in ["sleep", "cuddle", "bathe"]
					if not actor._held.is_visible_in_tree():
						bad["%s/%s: sumiu" % [entry[0].id, entry[1].pose]] = tag
					elif actor._rig.holding._seat == 2:
						seen[entry[1].pose] = true
						var what := _crossed(view, actor)
						if what != "":
							bad["%s/%s: atravessa %s" % [entry[0].id, entry[1].pose, what]] = tag
						if absf(_low(actor._held)) > 0.01:
							bad["%s/%s: a %.1f cm do chão" % [entry[0].id, entry[1].pose, _low(actor._held) * 100.0]] = tag
					elif abed:
						bad["%s/%s: na mão de quem está deitado" % [entry[0].id, entry[1].pose]] = tag
					view.free()
	for key in bad:
		check(false, "%s (%s)" % [key, bad[key]])
	for pose in ["sit", "dress", "sleep", "bathe"]:
		check(seen.has(pose), "%s: pousou em algum lugar" % pose)


func _low(piece: MeshInstance3D) -> float:
	var low := INF
	for p in piece.mesh.get_faces():
		low = minf(low, (piece.global_transform * p).y * Grid.cell_meters)
	return low


## Com a cama cercada de caixotes, a carga vai para junto da parede mais perto: não some nem atravessa nada.
func test_without_room_beside_the_bed_it_leans_on_the_wall() -> void:
	var loads := kit._loads()
	var bed := _piece("bed")
	for at: Vector2i in [Vector2i(2, 2), Vector2i(3, 3)]:
		var view := _house(Room._room_with(bed, at, 0, true), [maker._occupant(1, 1, "bed")])
		var actor = view.occupant_nodes[1]
		_give(actor, loads["balde (alça)"])
		_run(actor, 30)
		check(actor._held.is_visible_in_tree(), "cama em %s: à vista" % at)
		eq(_crossed(view, actor), "", "cama em %s cercada" % at)
		view.free()


func _in_people(actor, others: Array) -> float: # m² da planta da carga sob o corpo de alguém
	var plan := _plan(actor)
	var worst := 0.0
	for other in others:
		for part: MeshInstance3D in _pieces_of(other):
			if other._held != null and (part == other._held):
				continue
			var box: AABB = part.global_transform * part.mesh.get_aabb()
			worst = maxf(worst, plan.intersection(Rect2(box.position.x, box.position.z, box.size.x, box.size.z)).get_area() if part.get_parent() != other else 0.0)
	return worst * Grid.cell_meters * Grid.cell_meters


func test_it_does_not_go_down_on_the_neighbour() -> void:
	var loads := kit._loads()
	var chair := _piece("chair")
	for turn: int in [0, 90, 180, 270]:
		for off: Vector2i in [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]:
			var view := _house(Room._room_with(chair, Vector2i(2, 2), 0, false), [maker._occupant(1, 5, "chair", "meal"), maker._occupant(2, 5)])
			var actor = view.occupant_nodes[1]
			var other = view.occupant_nodes[2]
			var side := 0.62
			other.set_use_motion("sit")
			other.place(actor.position + Vector3(off.x, 0, off.y) * side)
			other.rotation.y = deg_to_rad(turn)
			other.rest_yaw = other.rotation.y
			_give(actor, loads["balde (alça)"])
			_give(other, loads["balde (alça)"])
			for step in 30:
				other.advance(0.05)
				actor.advance(0.05)
			if actor._rig.holding._seat == 2:
				var under := _in_people(actor, [other])
				check(under < 0.0002, "vizinho em %s virado %d: %.0f cm² embaixo dele" % [off, turn, under * 10000.0])
				if other._rig.holding._seat == 2:
					check(not _plan(actor).intersects(_plan(other)), "vizinho em %s virado %d: uma carga na outra" % [off, turn])
			view.free()


## No andar de cima e no morro: o piso é o da casa, não a encosta embaixo dela.
func test_it_goes_down_on_the_floor_of_the_storey_and_of_the_hill() -> void:
	var loads := kit._loads()
	var kept := [Grid.hills, Grid.hill_nx, Grid.hill_ny, Grid.hill_top]
	for hilly in [false, true]:
		if hilly:
			var corners := PackedFloat32Array()
			for z in 31:
				for x in 31:
					corners.append(x * 0.4 + z * 0.1)
			Grid.use_hills(corners.to_byte_array(), 30, 30)
		for level: int in [0, 1]:
			for who: String in ["morador", "jogador"]:
				var info := Room._room_with(_piece("chair"), Vector2i(2, 2), 0, false)
				info.floors = 2
				var upper: Dictionary = info.layout[0].duplicate(true)
				upper.level = 1
				info.layout.append(upper)
				var one: Dictionary = maker._occupant(1, 5)
				one.floor = {"value": level}
				var view := _house(info, [one])
				view.set_floor(level)
				var actor = view.occupant_nodes[1]
				if who == "jogador":
					actor = kit_actor()
					actor.position = view.global_position + Vector3(12.5, 0, 13.5)
					view.adopt_switched(1, actor, level)
				actor.set_use_motion("drink")
				_give(actor, loads["caixa grande"])
				_run(actor, 30)
				var floor_y: float = (view.global_position.y + level * Grid.floor_height()) * Grid.cell_meters
				var tag := "%s, andar %d%s" % [who, level, ", no morro" if hilly else ""]
				check(actor._rig.holding._seat == 2, "%s: pousou" % tag)
				check(absf(_low(actor._held) - floor_y) < 0.01, "%s: a %.1f cm do piso" % [tag, (_low(actor._held) - floor_y) * 100.0])
				view.release_guided()
				view.free()
				if who == "jogador":
					actor.free()
	Grid.hills = kept[0]; Grid.hill_nx = kept[1]; Grid.hill_ny = kept[2]; Grid.hill_top = kept[3]


func kit_actor() -> NpcActor:
	kit.tree = tree
	return kit._actor(MAN, "", false)


## Em 1ª pessoa a câmera gira o corpo: a carga pousada fica onde está; só o golpe que passaria por cima a tira dali.
func test_turning_the_camera_does_not_move_the_load_on_the_ground() -> void:
	var loads := kit._loads()
	for kind: String in ["", "hoe", "hammer", "rod"]:
		for name: String in ["balde (alça)", "caixa grande"]:
			kit.tree = tree
			var actor: NpcActor = kit._actor(MAN, kind, false, {"held": {"item_id": 4, "design_id": int(loads[name].id), "pose": "hold"}})
			actor.set_held_design(loads[name])
			actor.driven = true
			if kind == "":
				actor.set_action(0, null)
				actor.set_use_motion("drink")
			actor.aim(0.0)
			_run(actor, 30)
			if actor._rig.holding._seat != 2:
				check(name == "balde (alça)" and kind in ["", "hammer"], "%s, %s: na mão" % [kind, name])
				actor.free()
				continue
			var at := actor._held.global_position
			var needless := 0.0
			var under := 0
			for step in 126:
				actor.aim(step * 0.05)
				var hit := kind != "" and _swing_over(actor)
				actor.advance(1.0 / 60.0)
				var gone := at.distance_to(actor._held.global_position) * Grid.cell_meters
				at = actor._held.global_position
				if not hit and actor._clock - actor._rig.holding._from_at > 0.3:
					needless = maxf(needless, gone)
				under += 1 if hit else 0
			check(needless < 0.005, "%s, %s: mudou %.1f cm sem o golpe passar por cima" % [kind, name, needless * 100.0])
			check(under < 60, "%s, %s: %d quadros com o golpe por cima dela" % [kind, name, under])
			actor.free()


## O golpe inteiro passa por cima da carga (as duas plantas, viradas como estão)?
func _swing_over(actor) -> bool:
	var part: Rect2 = actor.swing().full
	var box: AABB = actor._held.mesh.get_aabb()
	var swept := PackedVector2Array(); var load := PackedVector2Array()
	for c: Vector2 in [Vector2(0, 0), Vector2(1, 0), Vector2(1, 1), Vector2(0, 1)]:
		var p := part.position + part.size * c
		var at: Vector3 = actor.global_transform * Vector3(p.x, 0, p.y)
		swept.append(Vector2(at.x, at.z))
		at = actor._held.global_transform * (box.position + box.size * Vector3(c.x, 0, c.y))
		load.append(Vector2(at.x, at.z))
	return not Geometry2D.intersect_polygons(swept, load).is_empty()


## O cômodo só é lido quando algo muda: parado, ou só girando, ninguém procura lugar de novo.
func test_who_stands_still_does_not_look_for_a_place_again() -> void:
	var actor := kit_actor()
	actor.driven = true
	actor.set_action(0, null)
	actor.set_use_motion("drink")
	var asked := [0]
	actor.street_around = func(_who) -> Dictionary:
		asked[0] += 1
		return {"walls": [] as Array[Rect2], "things": [] as Array[Rect2]}
	_give(actor, kit._loads()["caixa grande"])
	_run(actor, 20)
	for step in 60:
		actor.aim(step * 0.05)
		actor.advance(0.02)
	eq(asked[0], 1, "uma leitura do entorno")
	actor.free()


## A peça e o corpo (tronco e cabeça), em cada pose de poder e correndo, na entrada, no meio e na volta.
func test_the_load_does_not_enter_the_body_in_power_poses() -> void:
	var loads := kit._loads()
	for name: String in loads:
		for what: String in ["charge", "fire", "cast", "fly", "hover", "glide", "swing", "dash", "land", "run", "sway"]:
			for other in [false, true]:
				kit.tree = tree
				var actor: NpcActor = kit._actor(MAN, "", false, {"held": {"item_id": 4, "design_id": int(loads[name].id), "pose": "hold"}})
				actor.set_held_design(loads[name])
				actor.set_action(0, null)
				_run(actor, 20)
				if what == "run":
					actor.running = true
					actor.glide_to(actor.position + Vector3(0, 0, 8), 2.5)
				elif what != "sway":
					actor.power = PowerBody.new(actor)
					actor.power.other_hand = other
					actor.power.strike_pose(what)
					actor.power.lift = 0.6 if what in ["fly", "hover", "glide", "swing"] else 0.0
				var deep := 0.0; var far := 0.0; var jump := 0.0
				var last: Vector3 = actor.to_local(actor._held.global_position)
				for step in 60:
					if step == 45 and actor.power != null:
						actor.power.strike_pose("")
						actor.power.lift = 0.0
					if what == "sway":
						actor.sway = Vector3(0.3, 0.0, 0.25) * sin(step / 60.0 * TAU)
					actor.advance(1.0 / 60.0)
					deep = maxf(deep, Hold.inside(actor, actor._held))
					if actor._clock - actor._rig.holding._from_at > 0.31: # a passar de uma mão para a outra não conta
						far = maxf(far, minf(Hold.skin_gap(actor._held, Hold.palm(actor, 0)), Hold.skin_gap(actor._held, Hold.palm(actor, 1))))
				var tag := "%s, %s%s" % [name, what, " (outra mão)" if other else ""]
				check(deep < 0.01, "%s: entra %.1f cm no corpo" % [tag, deep * 100.0])
				check(far < Hold.NEAR_M, "%s: a %.1f cm da mão" % [tag, far * 100.0])
				actor.power = null
				actor.free()


## No golpe curto (parede à frente) as duas mãos seguem no cabo, em qualquer corpo.
func test_both_hands_stay_on_the_handle_in_the_short_swing() -> void:
	for body: String in Hold.BODIES:
		if body.begins_with("sem"):
			continue
		for kind: String in Hold.TWO:
			kit.tree = tree
			var actor: NpcActor = kit._actor(Hold.BODIES[body], kind, false)
			actor.work_yaw = actor.rotation.y
			actor.rest_yaw = actor.rotation.y
			actor.work_arc = SwingRoom.BRIEF
			var far := 0.0; var deep := 0.0; var shown := 0
			for step in 80:
				actor.advance(0.05)
				if step < 15 or not actor._tool.is_visible_in_tree():
					continue
				shown += 1
				far = maxf(far, maxf(Hold.gap(actor._tool, Hold.palm(actor, 0)), Hold.gap(actor._tool, Hold.palm(actor, 1))))
				deep = maxf(deep, Hold.inside(actor, actor._tool))
			check(shown > 20, "%s, %s: trabalha" % [kind, body])
			check(far < Hold.NEAR_M, "%s, corpo %s, golpe curto: uma mão a %.1f cm" % [kind, body, far * 100.0])
			check(deep < 0.01, "%s, corpo %s, golpe curto: entra %.1f cm no corpo" % [kind, body, deep * 100.0])
			actor.free()


## Pousar e apanhar leva 0,3 s com poder ou sem: a peça nunca salta de um quadro para o outro.
func test_the_load_goes_down_without_a_leap_with_or_without_power() -> void:
	var loads := kit._loads()
	for name: String in ["balde (alça)", "caixa grande"]:
		var worst := {}
		for pose: String in ["sem poder", "", "charge", "cast"]:
			var actor := kit_actor()
			actor.set_action(0, null)
			_give(actor, loads[name])
			if pose != "sem poder":
				actor.power = PowerBody.new(actor)
				actor.power.strike_pose(pose)
			_run(actor, 20)
			actor.set_use_motion("drink")
			var last := actor._held.global_position
			var down := false
			var leap := 0.0
			for step in 180:
				if step == 90:
					actor.set_use_motion("")
				actor.advance(1.0 / 120.0)
				down = down or actor._rig.holding.on_ground()
				leap = maxf(leap, last.distance_to(actor._held.global_position) * Grid.cell_meters)
				last = actor._held.global_position
			check(down, "%s, %s: pousou" % [name, pose])
			worst[pose] = leap
			actor.power = null
			actor.free()
		for pose: String in worst:
			check(worst[pose] < 0.12, "%s, poder '%s': salta %.1f cm num quadro (sem poder, %.1f)" % [name, pose, worst[pose] * 100.0, worst["sem poder"] * 100.0])


func _wood() -> Scenery:
	var land := {}
	for y in 16:
		for x in 16:
			land[Vector2i(x, y)] = 1
	var wood := Scenery.new()
	tree.root.add_child(wood)
	wood.build(land, {}, [])
	return wood


## Na rua a carga não pousa dentro do tronco (nem do toco) nem da pedra, por qualquer lado que a pessoa esteja deles.
func test_on_the_street_it_does_not_go_down_inside_a_trunk_or_a_rock() -> void:
	var loads := kit._loads()
	var wood := _wood()
	var npcs := NpcRenderer.new()
	npcs.nature = wood.solid_near
	var solids: Array[Rect2] = []
	for cell: Vector2i in [wood._tree_index.keys()[0], wood._tree_index.keys()[7], wood._stones.keys()[0]]:
		var mine: Rect2 = Scenery._plan(wood._trunk_raw[wood._tree_index[cell]], Scenery.TRUNK_RADIUS) if wood._tree_index.has(cell) else wood._stones[cell]
		solids.append(mine)
		for name: String in ["balde (alça)", "caixa grande"]:
			for side in 8:
				for turn in 8:
					var actor := kit_actor()
					actor.set_action(0, null)
					actor.street_around = npcs._around_person
					var off := Vector2.from_angle(side * TAU / 8.0) * (mine.size.x * 0.5 + 0.38)
					actor.place(Vector3(mine.get_center().x + off.x, 0.0, mine.get_center().y + off.y))
					actor.rotation.y = turn * TAU / 8.0
					actor.rest_yaw = actor.rotation.y
					actor.set_use_motion("drink")
					_give(actor, loads[name])
					_run(actor, 30)
					if actor._rig.holding.on_ground():
						for solid in wood.solid_near(cell):
							check(not _plan(actor).intersects(solid.grow(-solid.size.x * 0.05)), "%s em %s, lado %d, virada %d: dentro do tronco ou da pedra" % [name, cell, side, turn])
					actor.free()
	npcs.free()
	wood.free()
	var app = await Street.city_app(tree)
	check(app.world_view.npcs.nature.is_valid(), "o mundo liga as árvores à rua")
	eq(app.world_view.npcs.nature.call(Vector2i(2, 2)), app.world_view.terrain.solid_near(Vector2i(2, 2)), "as do terreno à vista")
	app.free()


## A árvore que o motor não aceita (rua, quintal limpo) não ocupa lugar.
func test_a_tree_the_engine_refuses_takes_no_room() -> void:
	var wood := _wood()
	var cell: Vector2i = wood._tree_index.keys()[0]
	var before := wood.solid_near(cell).size()
	wood.apply_clear([{"x": cell.x, "y": cell.y, "w": 1, "h": 1}])
	eq(wood.solid_near(cell).size(), before - 1, "a árvore escondida saiu da conta")
	wood.free()


## Carga que não se vê (ou que já não existe) não ocupa lugar no chão.
func test_a_load_out_of_sight_takes_no_room() -> void:
	var actor := kit_actor()
	actor.set_action(0, null)
	actor.set_use_motion("drink")
	_give(actor, kit._loads()["caixa grande"])
	_run(actor, 30)
	eq(LoadSpot.taken_by(actor).size(), 2, "o corpo e a carga pousada")
	actor._held.visible = false
	eq(LoadSpot.taken_by(actor).size(), 1, "carga apagada")
	var held: MeshInstance3D = actor._held
	actor._held = null
	eq(LoadSpot.taken_by(actor).size(), 1, "sem carga")
	actor._held = held
	actor.free()


## Com a carga no chão, a pessoa troca para uma peça de vestir nas costas: a peça não ocupa o chão nem deixa lugar guardado andando com ela.
func test_a_piece_worn_on_the_back_takes_no_room() -> void:
	var actor := kit_actor()
	actor.set_action(0, null)
	actor.set_use_motion("drink")
	var load: Dictionary = kit._loads()["caixa grande"]
	_give(actor, load)
	_run(actor, 30)
	eq(LoadSpot.taken_by(actor).size(), 2, "a carga no chão")
	var pack := load.duplicate(true)
	pack.id = 9104
	pack.usePoints = [{"name": "wear", "offset": [-0.2, 0.0, 0.0], "facing": 270.0, "pose": "walk"}]
	_give(actor, pack)
	_run(actor, 5)
	check(actor._held != null and actor._held.visible and actor.load_shape.is_empty(), "a peça está nas costas, à vista")
	eq(LoadSpot.taken_by(actor).size(), 1, "só o corpo")
	actor.free()


func _many(parts: int) -> MeshInstance3D:
	var list: Array = []
	for i in parts:
		list.append({"shape": "cylinder", "size": [0.05, 0.3], "offset": [i * 0.12, 0.15 + i * 0.01, 0], "axis": "y", "material": 1})
	var piece := MeshInstance3D.new()
	piece.mesh = preload("res://Scenes/render/design_mesh.gd").mesh_of(kit._design(9400 + parts, list))
	tree.root.add_child(piece)
	return piece


## Soltar uma peça de muitas partes não trava o quadro: o custo cresce com os vértices, não com o quadrado deles.
func test_letting_go_of_a_detailed_piece_is_cheap() -> void:
	var cost := {}
	var street := Node3D.new()
	tree.root.add_child(street)
	for parts: int in [7, 28]:
		var piece := _many(parts)
		var best := INF
		for turn in 4:
			var start := Time.get_ticks_usec()
			var prop := LooseProp.new(piece, street, Vector3.RIGHT, 1.0)
			best = minf(best, Time.get_ticks_usec() - start)
			var unique := {}
			for p in piece.mesh.get_faces():
				unique[p] = true
			eq(prop._points.size(), unique.size(), "%d partes: cada canto uma vez" % parts)
			prop.node.free()
		cost[parts] = best
		print("SOLTAR %d partes: %.1f ms" % [parts, best / 1000.0])
		piece.free()
	street.free()
	check(cost[28] < cost[7] * 9.0, "quatro vezes as partes: %.1f vezes o custo" % (cost[28] / cost[7]))
