extends "res://tests/test_base.gd"
## #678: os dois casos em que o rumo de quem trabalha já está dado: o corpo do jogador em 1ª pessoa (o da câmera) e a peça do ofício (a
## bigorna, a bancada). A ferramenta DESENHADA não passa da cerca, da parede nem do móvel vizinho em nenhum quadro.

const Swing := preload("res://tests/test_swing_room.gd")
const Use := preload("res://tests/test_use_motion.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Grid := preload("res://Scenes/grid.gd")
const TOOLS := ["hoe", "axe", "pick", "rod", "peel", "spear", "staff", "hammer"]
const CATALOGS := ["default-objects", "home-life", "home-build"]
const PLACES: Array[Vector2i] = [Vector2i(3, 2), Vector2i(4, 3), Vector2i(7, 2), Vector2i(7, 6), Vector2i(0, 1), Vector2i(1, 3), Vector2i(2, 2)] ## quintais, viela, fora e dentro


func _outdoors(trade: String, body: Dictionary) -> Node3D:
	var maker := Swing.new()
	maker.tree = tree
	var view: Node3D = maker._view(PLACES, trade, body, Vector3(0, 0, 1))
	for id in view.npcs.nodes:
		view.npcs.nodes[id].set_detail(true)
		view.npcs.nodes[id].driven = true
	view.npcs.use_edges(view.ground)
	return view


## `turn`: quanto a câmera gira por segundo; `off`: onde na célula o jogador parou. Devolve [pior passagem em m, onde, golpes vistos].
func _play(view: Node3D, yaw: float, turn: float, off: Vector3, free := false) -> Array:
	var worst := [0.0, "", {}]
	var edges := Swing._edges()
	var t := 0.0
	for id in view.npcs.nodes:
		var actor = view.npcs.nodes[id]
		actor.position = Grid.to_world(actor.cell) + off
		if free: # o controle: ninguém confere o golpe
			actor.street_near = func(_cell: Vector2i) -> Array[Rect2]: return [] as Array[Rect2]
		actor.forget_near()
	while t < 2.0:
		t += 0.05
		for id in view.npcs.nodes:
			var actor = view.npcs.nodes[id]
			actor.aim(yaw + turn * t)
			_note(worst, actor, edges, yaw, t) # se o quadro sai agora
			actor.advance(0.05)
			_note(worst, actor, edges, yaw, t)
	return worst


func _note(worst: Array, actor, edges: Array, yaw: float, t: float) -> void:
	var past: float = Swing._through(actor, edges)[0]
	if past > float(worst[0]):
		worst[0] = past
		worst[1] = "%s na célula %s, câmera %.0f°, t=%.2f" % [actor._tool_kind, actor.cell, rad_to_deg(yaw), t]
	if actor._tool != null and actor._tool.visible:
		worst[2][actor.work_arc] = true


func test_the_players_tool_never_crosses_a_fence_or_a_wall_with_the_camera_in_any_heading() -> void:
	NpcActor.frozen = false
	var arcs := {}
	for trade in ["Lavrador", "Lenhador", "Mineiro", "Pescador", "Padeiro", "Guarda", "Monge", "Ferreiro"]:
		var view := _outdoors(trade, Swing.BODIES[0])
		for k in 8:
			for off in [Vector3.ZERO, Vector3(0.2, 0, -0.15)]:
				var seen := _play(view, k * PI / 4.0, 0.0, off)
				check(float(seen[0]) < 0.005, "a ferramenta do jogador passa %.1f cm da borda: %s" % [float(seen[0]) * 100.0, seen[1]])
				arcs.merge(seen[2])
		var turning := _play(view, 0.0, 4.0, Vector3.ZERO)
		check(float(turning[0]) < 0.005, "girando a câmera, passa %.1f cm: %s" % [float(turning[0]) * 100.0, turning[1]])
		view.free()
	eq(arcs.has(SwingRoom.FULL) and arcs.has(SwingRoom.BRIEF), true, "onde cabe ele golpeia inteiro, onde aperta golpeia curto")
	var control := _outdoors("Lavrador", Swing.BODIES[0])
	check(float(_play(control, 0.0, 0.0, Vector3.ZERO, true)[0]) > 0.1, "sem conferir, a enxada atravessa: o teste vê")
	control.free()


## Parado com a câmera parada, o corpo do jogador não refaz a conta.
func test_a_still_player_asks_for_the_obstacles_once() -> void:
	NpcActor.frozen = false
	var view := _outdoors("Lavrador", Swing.BODIES[0])
	var actor = view.npcs.nodes[20]
	var asked := [0]
	actor.street_near = func(cell: Vector2i) -> Array[Rect2]:
		asked[0] += 1
		return view.npcs.room.obstacles(cell)
	actor.forget_near()
	for i in 40:
		actor.aim(i * 0.1)
		actor.advance(0.02)
	eq(asked[0], 1, "uma leitura do entorno, a câmera só gira o corpo")
	view.free()


## Todas as peças de catálogo em que se trabalha: [peça, uso] (o ponto da ação ou o uso com nome).
static func _work_pieces() -> Array:
	var out: Array = []
	for name in CATALOGS:
		for piece in JSON.parse_string(FileAccess.get_file_as_string("res://../../scenarios/catalog/%s.json" % name)).Objects:
			for point in piece.get("usePoints", []):
				if point.get("pose") == "work":
					out.append([piece, null])
			for use in piece.get("uses", []):
				if use.get("pose") == "work" or use.get("poseFallback") == "work":
					out.append([piece, use.id])
	return out


static func _lines(rect: Rect2) -> Array:
	var a := rect.position
	var b := rect.end
	return [[a, Vector2(b.x, a.y)], [Vector2(b.x, a.y), b], [b, Vector2(a.x, b.y)], [Vector2(a.x, b.y), a]]


func test_at_every_work_piece_the_tool_enters_neither_the_wall_nor_the_furniture_beside_it() -> void:
	NpcActor.frozen = false
	var pieces := _work_pieces()
	check(pieces.size() >= 2, "a bigorna e o balcão estão no catálogo (%d)" % pieces.size())
	var arcs := {}
	var tried := {}
	var maker := Use.new()
	maker.tree = tree
	for entry: Array in pieces:
		for at: Vector2i in [Vector2i(2, 0), Vector2i(0, 2), Vector2i(5, 2), Vector2i(2, 5), Vector2i(0, 0)]: # cada parede da sala e um canto
			for facing in [0, 90, 180, 270]:
				for crowded in [false, true]:
					var view := InteriorView.new()
					view.catalog = Use.AssetCatalog.load_default()
					tree.root.add_child(view)
					view.show_interior(_room_with(entry[0], at, facing, crowded), Vector2i(10, 10), Use.ActionLabels.new(), 3)
					var who: Dictionary = maker._occupant(1, 2, entry[0].id, entry[1])
					view.set_occupants([who])
					var actor = view.occupant_nodes[1]
					if actor.base_pose() != "work": # o uso tem animação própria (mexer a panela...): nenhuma ferramenta de cabo
						view.free()
						continue
					tried[entry[0].id] = true
					var edges: Array = []
					for box: AABB in view.wall_boxes():
						edges.append_array(_lines(Rect2(box.position.x, box.position.z, box.size.x, box.size.z)))
					var base: Vector3 = view._use_slots[entry[0].id][0].base
					for rect: Rect2 in view.furniture_near(Vector2(base.x, base.z), 3.0, actor.body_top()):
						if not rect.grow(0.01).has_point(Vector2(base.x, base.z)):
							edges.append_array(_lines(rect))
					var here := Vector2(actor.position.x, actor.position.z)
					edges = edges.filter(func(e: Array) -> bool: return Geometry2D.get_closest_point_to_segment(here, e[0], e[1]).distance_to(here) < 1.8)
					for kind: String in TOOLS:
						actor._set_tool_kind(kind)
						view.set_occupants([who])
						actor.rotation.y += 2.0 # chega virado para outro lado
						var worst := [0.0, "", {}]
						for step in 50:
							actor.advance(0.05)
							_note(worst, actor, edges, 0.0, step * 0.05)
						arcs.merge(worst[2])
						if entry[0].id == "anvil" and kind == "hammer" and not crowded and _backed(at, facing):
							check(not worst[2].is_empty(), "sem vizinho o ferreiro segue de martelo na mão: %s virada %d" % [at, facing])
						check(float(worst[0]) < 0.005, "%s em %s virada %d%s: entra %.1f cm: %s" % [entry[0].id, at, facing, " com vizinhos" if crowded else "", float(worst[0]) * 100.0, worst[1]])
					view.free()
	check(tried.has("anvil") and tried.has("counter"), "a bigorna e o balcão entram na conta: %s" % [tried.keys()])
	eq(arcs.has(SwingRoom.FULL), true, "onde há espaço o golpe é inteiro")


## O corpo do jogador dentro da casa (o boneco do mundo, adotado): a parede, o móvel ao lado e a peça que ele usa.
func test_the_player_at_the_anvil_keeps_the_hammer_off_the_walls_and_the_furniture() -> void:
	NpcActor.frozen = false
	var anvil: Dictionary = _work_pieces().filter(func(e: Array) -> bool: return e[0].id == "anvil")[0][0]
	var struck := 0
	for crowded in [false, true]:
		var view := InteriorView.new()
		view.catalog = Use.AssetCatalog.load_default()
		tree.root.add_child(view)
		view.show_interior(_room_with(anvil, Vector2i(2, 0), 0, crowded), Vector2i(10, 10), Use.ActionLabels.new(), 3)
		var actor := NpcActor.new()
		tree.root.add_child(actor)
		actor.setup(1, Vector2i(12, 10), 2, Use.ActionLabels.new())
		actor.set_detail(true)
		actor._set_tool_kind("hammer")
		view.guide_body(1, actor, 0)
		view.set_occupants([Use.new()._occupant(1, 2, "anvil")])
		var spot: Vector3 = view._use_of(Use.new()._occupant(1, 2, "anvil"), 1, 2, 0, {}).position
		actor.position = view.to_global(spot)
		var edges: Array = []
		for box: AABB in view.wall_boxes():
			edges.append_array(_lines(Rect2(box.position.x, box.position.z, box.size.x, box.size.z)))
		for rect: Rect2 in view.furniture_near(Vector2(spot.x, spot.z), 3.0, actor.body_top()):
			if not rect.grow(0.01).has_point(Vector2(view._use_slots.anvil[0].base.x, view._use_slots.anvil[0].base.z)):
				edges.append_array(_lines(rect))
		for k in 8:
			var worst := [0.0, "", {}]
			for step in 40:
				actor.aim(k * PI / 4.0)
				actor.advance(0.05)
				_note(worst, actor, edges, k * PI / 4.0, step * 0.05)
			struck += 0 if worst[2].is_empty() else 1
			check(float(worst[0]) < 0.005, "o martelo do jogador entra %.1f cm%s: %s" % [float(worst[0]) * 100.0, " com vizinhos" if crowded else "", worst[1]])
		view.release_guided()
		check(not actor.house_near.is_valid(), "fora da casa, volta a valer a rua")
		actor.free()
		view.free()
	check(struck >= 8, "e bate na bigorna onde cabe (%d de 16 rumos)" % struck)


## A peça de costas para uma parede, como o motor a põe (0 = a frente para +z).
static func _backed(at: Vector2i, facing: int) -> bool:
	return (facing == 0 and at.y == 0) or (facing == 90 and at.x == 0) or (facing == 180 and at.y == 5) or (facing == 270 and at.x == 5)


## A sala da peça, com ou sem uma caixa em cada célula vizinha.
static func _room_with(piece: Dictionary, at: Vector2i, facing: int, crowded: bool) -> Dictionary:
	var cells: Array = []
	var room: Array = []
	var walls: Array = []
	var box := {"id": "crate-678", "category": "furniture", "variationSeed": 0, "shape": [{"shape": "box", "size": [0.8, 1.2, 0.8], "offset": [0.0, 0.6, 0.0], "color": "5c4630"}]}
	var furniture := [{"id": piece.id, "variation": 0, "floor": 0, "cell": {"x": at.x, "y": at.y}, "facing": facing}]
	for y in 6:
		for x in 6:
			var cell := Vector2i(x, y)
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			room.append({"x": x, "y": y})
			for d: Vector2i in Use.DIRS:
				var n := cell + d
				if not Rect2i(0, 0, 6, 6).has_point(n):
					walls.append({"a": {"x": mini(x, n.x), "y": mini(y, n.y)}, "b": {"x": maxi(x, n.x), "y": maxi(y, n.y)}, "material": 1})
			if crowded and cell != at and maxi(absi(x - at.x), absi(y - at.y)) == 1:
				furniture.append({"id": box.id, "variation": 0, "floor": 0, "cell": {"x": x, "y": y}, "facing": 0})
	return {"building": 9, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": walls, "doors": []}], "rooms": [{"rooms": [{"kind": "sala", "cells": room}],
		"walls": [], "doors": []}], "occupants": [], "objects": {"format": 1, "catalog": [piece, box], "furniture": furniture}}
