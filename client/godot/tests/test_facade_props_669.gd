extends "res://tests/test_base.gd"
## #669: os enfeites de chão da fachada (cerca, caixote, tonel, bigorna, forno, pedra; a pilha do canteiro) ficavam na frente da porta e em
## cima da calçada, e o corpo os atravessava. Agora ficam encostados na fachada, com a borda a >= 0,6 m do eixo da porta e da linha da
## calçada (o centro da fileira de células na frente da parede), fora do poste do lampião; e entram no índice de quem desvia (#636).

const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const Dress := preload("res://Scenes/render/building_dress.gd")
const Site := preload("res://Scenes/render/work_site.gd")
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")
const Grid := preload("res://Scenes/grid.gd")

const ORIGIN := Vector2i(20, 20)
const WAY := 0.6 ## m
const BODY_TALL := 2.0 ## m: o que começa acima disto passa por cima de quem anda
## estilo -> [função, nome do tipo de local, tem peça no chão]
const STYLES := {
	"farm": ["workplace", "Lavoura", true], "market": ["workplace", "Mercado", true], "tavern": ["workplace", "Taverna", true],
	"smithy": ["workplace", "Ferraria", true], "bakery": ["workplace", "Padaria", true], "quarry": ["workplace", "Pedreira", true],
	"shop": ["workplace", "Oficina", true], "temple": ["workplace", "Templo", false], "lodging": ["lodging", "Hospedaria", false],
	"dwelling": ["dwelling", "Moradia", false], "structure": ["storage", "Depósito", false],
}
## As plantas do motor (3x3, 4x4, L) e a porta na quina; a porta abre para baixo (+y) antes de girar.
const PLANS := {
	"3x3": [3, 3, Vector2i(1, 2), []], "4x4": [4, 4, Vector2i(2, 3), []], "quina": [3, 3, Vector2i(0, 2), []],
	"L": [4, 4, Vector2i(1, 3), [Vector2i(2, 2), Vector2i(3, 2), Vector2i(2, 3), Vector2i(3, 3)]],
}
const TURNS: Array[Vector2i] = [Vector2i(0, 1), Vector2i(1, 0), Vector2i(0, -1), Vector2i(-1, 0)] ## para onde a porta abre


static func _turn(cell: Vector2i, facing: Vector2i, size: Vector2i) -> Vector2i:
	match facing:
		Vector2i(1, 0): return Vector2i(cell.y, size.x - 1 - cell.x)
		Vector2i(0, -1): return Vector2i(size.x - 1 - cell.x, size.y - 1 - cell.y)
		Vector2i(-1, 0): return Vector2i(size.y - 1 - cell.y, cell.x)
	return cell


## O prédio da planta `plan` com a porta para `facing`: pelas arestas do motor (`edged`) ou pelas células de material (servidor antigo).
func _building(plan: String, facing: Vector2i, edged: bool) -> Dictionary:
	var shape: Array = PLANS[plan]
	var size := Vector2i(shape[0], shape[1])
	var door := _turn(shape[2], facing, size)
	var cells := {}
	for y in size.y:
		for x in size.x:
			if not (shape[3] as Array).has(Vector2i(x, y)):
				cells[_turn(Vector2i(x, y), facing, size)] = true
	var footprint: Array = []
	var walls: Array = []
	var doors: Array = []
	for cell: Vector2i in cells:
		footprint.append({"cell": cell, "material": 2 if cell == door else (3 if edged else 1)})
		for d in TURNS:
			if not cells.has(cell + d):
				var opens: bool = cell == door and d == facing
				(doors if opens else walls).append({"a": cell.min(cell + d), "b": cell.max(cell + d), "material": 2 if opens else 1})
	var info := {"id": 1, "type": 3, "cell": ORIGIN, "floors": 1, "orientation": 0, "footprint": footprint, "door": door}
	if edged:
		info.walls = walls
		info.doors = doors
	return info


static func _state(style: String, closed := false) -> Dictionary:
	return {"function": STYLES[style][0], "location_type_name": STYLES[style][1], "type_name": STYLES[style][1], "closed": closed}


## (do eixo da porta, da linha da calçada) à borda mais perto da caixa `box`, em metros. A conta é do teste, não a do código.
static func _gaps(box: AABB, door: Vector2i, facing: Vector2i) -> Vector2:
	var middle := Vector2(ORIGIN + door) + Vector2(0.5, 0.5)
	var lo := Vector2(box.position.x, box.position.z) - middle
	var hi := Vector2(box.end.x, box.end.z) - middle
	var along := Vector2(lo.x, hi.x) if facing.x == 0 else Vector2(lo.y, hi.y)
	var out := Vector2(lo.y, hi.y) if facing.x == 0 else Vector2(lo.x, hi.x)
	if facing.x + facing.y < 0:
		out = Vector2(-out.y, -out.x)
	return Vector2(maxf(0.0, maxf(along.x, -along.y)), maxf(0.0, maxf(out.x - 1.0, 1.0 - out.y))) * Grid.cell_meters


static func _box_of(piece: MeshInstance3D) -> AABB:
	return piece.transform * piece.mesh.get_aabb()


func _engine_scale() -> Array:
	var old := [Grid.cell_meters, Grid.floor_meters, Grid.door_meters]
	Grid.floor_meters = 3.0 # o que o motor diz (WorldScale): andar de 3 m, porta de 2 m
	Grid.door_meters = 2.0
	return old


func _restore(old: Array) -> void:
	Grid.floor_meters = old[1]
	Grid.door_meters = old[2]


func test_no_prop_of_any_trade_stands_in_the_door_or_in_the_lane() -> void:
	var old := _engine_scale()
	for style in STYLES:
		eq(Dress.style_of(_state(style)), style, "o estado do teste dá o estilo")
		var worst := Vector2(INF, INF)
		var fewest := 99
		for plan in PLANS:
			for facing in TURNS:
				for edged in [true, false]:
					var renderer := BuildingRenderer.new()
					var info := _building(plan, facing, edged)
					var node: Node3D = renderer.make_building(info, _state(style))
					var on_ground := 0
					for piece in node.get_node("Dress").get_children():
						if not (piece is MeshInstance3D) or _box_of(piece).position.y * Grid.cell_meters >= BODY_TALL - 0.01:
							continue
						var gaps := _gaps(_box_of(piece), info.door, facing)
						worst = worst.min(gaps)
						on_ground += 1
						for lamp: MeshInstance3D in node.find_children("Lamp*", "MeshInstance3D", true, false):
							var a := _box_of(piece)
							var b := _box_of(lamp)
							check(not Rect2(a.position.x, a.position.z, a.size.x, a.size.z).intersects(Rect2(b.position.x, b.position.z, b.size.x, b.size.z)),
								"%s %s %s: fora do poste do lampião" % [style, plan, facing])
					fewest = mini(fewest, on_ground)
					node.free()
					renderer.free()
		check(worst.x >= WAY - 0.001, "%s: a >= 0,6 m do eixo da porta (%.2f m)" % [style, worst.x])
		check(worst.y >= WAY - 0.001, "%s: a >= 0,6 m da linha da calçada (%.2f m)" % [style, worst.y])
		eq(fewest > 0, STYLES[style][2], "%s: o ofício continua à vista no chão em toda planta (%d peças)" % [style, fewest])
	_restore(old)


## As tábuas de fechado ficam na porta fechada, não na frente dela, e a placa acima de quem entra.
func test_a_closed_shop_is_boarded_on_the_door_itself() -> void:
	var old := _engine_scale()
	for style in STYLES:
		var renderer := BuildingRenderer.new()
		var info := _building("3x3", Vector2i(0, 1), true)
		var node: Node3D = renderer.make_building(info, _state(style, true))
		for piece in node.get_node("Dress").get_children():
			if piece is MeshInstance3D and _box_of(piece).position.y * Grid.cell_meters < BODY_TALL - 0.01:
				check(_gaps(_box_of(piece), info.door, Vector2i(0, 1)).y >= WAY - 0.001, "%s fechado: nada na calçada (%s)" % [style, piece.name])
		var label := node.get_node_or_null("Dress/SignText") as Label3D
		if label != null: # virado para a câmera, o nome de ~1 m de largura não pode entrar na parede
			var out := label.position.z - float(ORIGIN.y + 3)
			check(out >= 0.4, "%s: o nome da placa fora da parede (%.2f)" % [style, out])
			check(label.position.y * Grid.cell_meters >= BODY_TALL, "%s: e acima de quem entra" % style)
		node.free()
		renderer.free()
	_restore(old)


func _site(plan: String, facing: Vector2i, progress: float) -> Array:
	var info := _building(plan, facing, true)
	var work := {"id": 9, "progress": progress, "materials": [{"needed": 20, "placed": 2, "on_site": 18}]}
	return [info, Site.make(info, work, Grid.floor_height())]


func test_the_material_and_the_scaffold_of_a_site_keep_off_the_door_and_the_lane() -> void:
	var old := _engine_scale()
	var worst := {}
	for plan in PLANS:
		for facing in TURNS:
			for progress in [0.0, 0.1, 0.3, 0.6, 0.9]:
				var made := _site(plan, facing, progress)
				var pile := 0
				for piece in (made[1] as Node3D).get_children():
					var kind := String(piece.name).trim_prefix("@").get_slice("@", 0).rstrip("0123456789")
					if not (kind in ["Material", "Scaffold", "Plank"]) or _box_of(piece).position.y * Grid.cell_meters >= BODY_TALL:
						continue
					pile += int(kind == "Material")
					var gaps := _gaps(_box_of(piece), made[0].door, facing)
					var before: Vector2 = worst.get(kind, Vector2(INF, INF))
					# a tábua e as varas do fundo do lote estão longe: contam as da frente
					worst[kind] = before.min(gaps)
				check(pile > 0, "%s %s: o material do lote à vista (%.0f%%)" % [plan, facing, progress * 100.0])
				made[1].free()
	for kind in worst:
		check(worst[kind].y >= WAY - 0.001, "%s: a >= 0,6 m da calçada (%.2f m)" % [kind, worst[kind].y])
	for kind in ["Material", "Scaffold"]:
		check(worst[kind].x >= WAY - 0.001, "%s: a >= 0,6 m do eixo da porta (%.2f m)" % [kind, worst[kind].x])
	_restore(old)


## O índice de quem desvia (#636) conhece os enfeites desenhados e esquece os do prédio que saiu.
func test_the_index_holds_the_props_of_a_dressed_building() -> void:
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	renderer.upsert(_building("3x3", Vector2i(0, 1), true), _state("farm"))
	check(not renderer.posts.props.get(1, []).is_empty(), "a cerca e o feno estão no índice")
	eq(renderer.posts.all().size(), 1, "e não contam como poste de lampião")
	for rect: Rect2 in renderer.posts.props[1]:
		check(not renderer.posts.near(rect.get_center()).is_empty(), "achado pela célula em que está")
	renderer.remove(1)
	check(renderer.posts.by_cell.is_empty() and renderer.posts.props.is_empty(), "o prédio saiu: os enfeites também")
	renderer.free()


## Quem ainda chega perto não atravessa: o jogador no WASD rente à parede e o morador espalhado numa célula cheia.
func test_neither_the_player_nor_a_spread_resident_crosses_a_prop() -> void:
	for style in STYLES:
		if not STYLES[style][2]:
			continue
		var renderer := BuildingRenderer.new()
		tree.root.add_child(renderer)
		renderer.upsert(_building("3x3", Vector2i(0, 1), true), _state(style))
		var rects: Array = renderer.posts.props[1]
		var facade := float(ORIGIN.y) + 3.0
		for from in [Vector2(ORIGIN.x - 1.0, facade + 0.2), Vector2(ORIGIN.x + 2.4, facade + 1.0), Vector2(ORIGIN.x + 0.4, facade + 1.0)]:
			var way := Vector2.RIGHT if from.x < ORIGIN.x else Vector2.UP # ao longo da parede; da rua contra ela
			var body := PlayerBody.new()
			body.place(from)
			var closest := INF
			for i in 150:
				body.furniture.assign(LampPosts.obstacles(renderer.posts.around(body.pos, 4.0), PlayerBody.FURNITURE_RADIUS))
				body.advance(body.steer(way, 2.0 * 0.15), 2.0, 1.0 / 60.0)
				closest = minf(closest, LampPosts.nearest_prop_m(body.pos, rects))
			check(closest >= 0.27, "%s: o jogador de %s fica fora do enfeite (%.2f m)" % [style, from, closest])
		for x in 3:
			for count in range(2, 9):
				var offsets := NpcRenderer.spread_offsets(range(count))
				for id in offsets:
					var center := Grid.to_world(ORIGIN + Vector2i(x, 3))
					var spot := NpcRenderer.clear_of_posts(center + offsets[id], renderer.posts, center)
					var gap := LampPosts.nearest_prop_m(Vector2(spot.x, spot.z), rects)
					check(gap >= 0.27, "%s: vaga %d de %d fora do enfeite (%.2f m)" % [style, id, count, gap])
		renderer.free()
