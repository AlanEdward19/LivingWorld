extends "res://tests/test_base.gd"
## #636: o poste do lampião ficava a 1,15 célula da porta e meia célula de lado, em cima da linha da calçada (0,2 m do centro da fileira
## de células na frente da parede, por onde o motor leva quem passa e onde quem chega para): o corpo da Helena parava com o poste na
## cintura. Agora o poste fica encostado na fachada, a >= 0,6 m do eixo da porta e da calçada; e quem ainda chega perto (o jogador solto,
## o morador desviado ou espalhado numa célula cheia) não o atravessa.

const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")
const WallPanels := preload("res://Scenes/wall_panels.gd")
const Grid := preload("res://Scenes/grid.gd")

const ORIGIN := Vector2i(20, 20)
const DOOR := Vector2i(21, 22) ## a célula da porta (1, 2) da casa 3x3; abre para +y (z)
const DT := 1.0 / 60.0


## A casa 3x3 com a porta embaixo de (1, 2): pelas arestas do motor (`edged`) ou pelas células de material (servidor antigo).
func _house(edged: bool) -> Dictionary:
	var footprint: Array = []
	var walls: Array = []
	var doors: Array = []
	for y in 3:
		for x in 3:
			var cell := Vector2i(x, y)
			footprint.append({"cell": cell, "material": 2 if cell == Vector2i(1, 2) else (3 if edged else 1)})
			for d in [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]:
				var n: Vector2i = cell + d
				if n.x >= 0 and n.y >= 0 and n.x < 3 and n.y < 3:
					continue
				var edge := {"a": cell.min(n), "b": cell.max(n), "material": 2 if cell == Vector2i(1, 2) and d == Vector2i(0, 1) else 1}
				(doors if edge.material == 2 else walls).append(edge)
	var info := {"id": 1, "type": -1, "cell": ORIGIN, "floors": 1, "orientation": 0, "footprint": footprint}
	if edged:
		info.walls = walls
		info.doors = doors
	return info


static func _m(units: float) -> float:
	return units * Grid.cell_meters


func test_the_post_stands_against_the_facade_clear_of_the_door_axis_and_the_lane() -> void:
	for edged in [true, false]:
		var renderer := BuildingRenderer.new()
		var node: Node3D = renderer.make_building(_house(edged))
		var poles := node.find_children("LampPost", "", true, false)
		check(not poles.is_empty(), "a porta tem poste (%s)" % ("arestas" if edged else "células"))
		var axis_x := float(DOOR.x) + 0.5
		var facade_z := float(DOOR.y) + 1.0
		var lane_z := facade_z + 0.5 # o centro da fileira de células na frente da parede
		for pole: Node3D in poles:
			var p := Vector2(pole.position.x, pole.position.z)
			var tag := "%s em %s" % ["arestas" if edged else "células", p]
			check(_m(absf(p.x - axis_x)) >= 0.6, "a >= 0,6 m do eixo da porta (%s: %.2f m)" % [tag, _m(absf(p.x - axis_x))])
			check(_m(absf(p.y - lane_z)) >= 0.6, "a >= 0,6 m da linha da calçada (%s: %.2f m)" % [tag, _m(absf(p.y - lane_z))])
			check(p.y > facade_z and _m(p.y - facade_z) <= 0.15, "encostado na fachada, por fora (%s)" % tag)
			var bulb := node.find_child("Lamp", true, false) as MeshInstance3D
			check(p.y - bulb.mesh.get_aabb().size.z / 2.0 >= facade_z, "o globo do lampião inteiro fora da parede (%s)" % tag)
			for stop in [Vector2(axis_x, lane_z), Vector2(axis_x, facade_z)]: # quem chega para na frente da porta ou na soleira
				check(_m(p.distance_to(stop)) >= 0.5, "a >= 0,5 m de quem para em %s (%s: %.2f m)" % [stop, tag, _m(p.distance_to(stop))])
		node.free()
		renderer.free()


func test_the_index_holds_the_drawn_posts_and_forgets_a_removed_building() -> void:
	var renderer := BuildingRenderer.new()
	renderer.merged = false
	tree.root.add_child(renderer)
	renderer.upsert(_house(true))
	var drawn: Array = renderer.nodes[1].find_children("LampPost", "", true, false)
	eq(renderer.posts.all().size(), drawn.size(), "um poste no índice por poste desenhado")
	var post: Vector2 = renderer.posts.all()[0]
	check(not renderer.posts.near(post).is_empty(), "achado pela célula em que está")
	renderer.remove(1)
	eq(renderer.posts.all().size(), 0, "o prédio saiu: o poste também")
	check(renderer.posts.by_cell.is_empty(), "nenhuma célula guarda poste de prédio que saiu")
	renderer.free()


## O jogador no WASD pode andar rente à parede: o rumo contorna o poste (de frente, para), como o móvel da #538; o motor recebe o mesmo rumo.
func test_the_player_never_walks_through_a_post() -> void:
	var post := LampPosts.spot(DOOR, Vector3(0, 0, 1), {DOOR: 2, DOOR + Vector2i(1, 0): 1, DOOR - Vector2i(1, 0): 1})
	var index := LampPosts.new()
	index.put(1, PackedVector2Array([Vector2(post.x, post.z)]))
	for offset in [0.0, 0.2]: # de frente e de raspão (do lado da rua; sem o desvio, a 0,3 m do eixo: dentro do corpo)
		var body := PlayerBody.new()
		body.place(Vector2(post.x - 1.0, post.z + offset))
		var closest := INF
		for i in 120:
			body.furniture.assign(LampPosts.obstacles(index.around(body.pos, 4.0), PlayerBody.FURNITURE_RADIUS))
			body.advance(body.steer(Vector2.RIGHT, 2.0 * 0.15), 2.0, DT)
			closest = minf(closest, body.pos.distance_to(Vector2(post.x, post.z)))
		check(closest >= LampPosts.clearance() - 0.01, "o centro do corpo nunca a menos de %.2f m do poste (%.2f m)" % [LampPosts.CLEAR_M, _m(closest)])
		if offset > 0.0:
			check(body.pos.x > post.x + 0.3, "de raspão, desliza e passa (x=%.2f)" % body.pos.x)


## O morador numa célula cheia é espalhado num anel (só no desenho): a vaga que cai no poste sai para fora dele.
func test_a_crowd_spread_in_front_of_the_door_keeps_off_the_post() -> void:
	var post := LampPosts.spot(DOOR, Vector3(0, 0, 1), {DOOR: 2})
	var index := LampPosts.new()
	index.put(1, PackedVector2Array([Vector2(post.x, post.z)]))
	var front := DOOR + Vector2i(0, 1)
	for count in range(2, 9):
		var ids: Array = range(count)
		var offsets := NpcRenderer.spread_offsets(ids)
		for id in ids:
			var spot := NpcRenderer.clear_of_posts(Grid.to_world(front) + offsets[id], index)
			check(Vector2(spot.x, spot.z).distance_to(Vector2(post.x, post.z)) >= LampPosts.clearance() - 0.001,
				"%d na célula: a vaga %d fora do poste (%s)" % [count, id, spot])


## Quem anda pela calçada e desvia de alguém parado do lado da rua vai para o lado da parede: nunca até cruzar o poste.
func test_a_walker_dodging_a_still_person_never_crosses_the_post() -> void:
	var post := LampPosts.spot(DOOR, Vector3(0, 0, 1), {DOOR: 2, DOOR + Vector2i(1, 0): 1, DOOR - Vector2i(1, 0): 1})
	var index := LampPosts.new()
	index.put(1, PackedVector2Array([Vector2(post.x, post.z)]))
	var lane_z := float(DOOR.y) + 1.5
	var base := Vector3(post.x, 0, lane_z)
	var still := {}
	var person := Vector3(post.x + 0.1, 0, lane_z + 0.25) # parado do lado da rua: o desvio empurra para a parede
	still[NpcRenderer._key(person.x, person.z)] = [Vector4(person.x, 0, person.z, 9.0)]
	var free := NpcRenderer.steer_away(base, Vector3(1, 0, 0), still)
	check((base + free).distance_to(post) < LampPosts.clearance(), "sem o poste no desvio, o corpo cairia nele (%.2f)" % (base + free).distance_to(post))
	var dodge := NpcRenderer.steer_away(base, Vector3(1, 0, 0), still, -1, index)
	check((base + dodge).distance_to(Vector3(post.x, 0, post.z)) >= LampPosts.clearance() - 0.001, "com o poste, passa fora dele (%s)" % dodge)
	check(dodge.z < 0.0, "e ainda desvia de quem está parado (%s)" % dodge)
