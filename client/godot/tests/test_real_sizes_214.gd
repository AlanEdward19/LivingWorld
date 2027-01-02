extends "res://tests/test_base.gd"
## #214: a régua do mundo desenhado: a caixa da malha com a escala aplicada, em metros, contra a medida de verdade de cada peça. O dono viu a pessoa grande demais perto
## dos prédios e da rua; não era ela (1,70 m é 1,70 m), eram o toldo a 1,8 m do chão, o poste de 1,3 m, a árvore de rua baixa e a lente de 102 graus.

const Probe := preload("res://Scenes/dev/scale_probe.gd")
const Renderer := preload("res://Scenes/render/building_renderer.gd")
const Avenue := preload("res://Scenes/render/avenue_layer.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")
const Country := preload("res://Scenes/render/country_front.gd")
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const Shape := preload("res://Scenes/render/vehicle_shape.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const Look := preload("res://Scenes/npc_look.gd")
const Grid := preload("res://Scenes/grid.gd")

## veículo -> [comprimento, largura, altura], cada um de quanto a quanto (m)
const VEHICLES := {"sedan": [[4.0, 4.9], [1.7, 2.1], [1.35, 1.6]], "compact": [[3.3, 4.1], [1.5, 1.9], [1.4, 1.65]], "wagon": [[4.2, 4.9], [1.65, 2.1], [1.4, 1.7]],
	"pickup": [[4.7, 5.6], [1.75, 2.2], [1.6, 2.0]], "van": [[4.5, 6.0], [1.8, 2.3], [1.9, 2.7]], "truck": [[6.0, 9.0], [2.1, 2.6], [2.6, 3.6]], "bus": [[6.5, 9.0], [2.0, 2.6], [2.6, 3.2]],
	"motorcycle": [[1.9, 2.3], [0.6, 0.95], [1.0, 1.35]], "scooter": [[1.6, 2.0], [0.55, 0.8], [1.0, 1.3]], "bicycle": [[1.6, 1.9], [0.45, 0.7], [0.95, 1.2]]}
const HEAD := 2.1 ## nada que avança sobre a calçada desce mais que isto


class Streets:
	var kind := "City"
	var roads := {}


var _floor := Grid.floor_meters


func after() -> void:
	Grid.floor_meters = _floor
	Urban.roads = {}
	Country.small = false


func _inside(got: float, from: float, to: float, what: String) -> void:
	check(got >= from - 0.011 and got <= to + 0.011, "%s: %.2f m, de verdade %.2f a %.2f" % [what, got, from, to])


func test_the_street_furniture_has_real_sizes() -> void:
	var cells := {}
	var walls := {}
	for x in 60:
		for w in 6:
			cells[Vector2i(x, 20 + w)] = {"avenue": "c" if w in [0, 5] else "a"}
	for y in 60:
		for w in 6:
			if not cells.get(Vector2i(20 + w, y), {}).get("avenue", "") == "a":
				cells[Vector2i(20 + w, y)] = {"avenue": "c" if w in [0, 5] and (y < 21 or y > 24) else "a"}
	for x in range(28, 60): # fachada colada na calçada de um lado
		walls[Vector2i(x, 19)] = true
	var street := Avenue.new()
	await street.rebuild(cells, walls)
	var seen := {}
	for kind: Array in await street.furniture(walls):
		for piece: Array in kind[2]:
			var box: AABB = piece[0] * (kind[1] as Mesh).get_aabb()
			seen.get_or_add(kind[0], []).append([box.size * Grid.cell_meters, box.position.y * Grid.cell_meters, box])
	check(seen.has("Crowns") and seen.has("Trunks") and seen.has("Poles") and seen.has("StopPlates"), "há o que medir: %s" % [seen.keys()])
	for crown in seen.get("Crowns", []):
		_inside(crown[1], 2.9, 4.5, "a copa começa")
		_inside(crown[0][1] + crown[1], 6.0, 10.0, "a árvore de rua")
	for plate in seen.get("StopPlates", []):
		_inside(plate[1], 2.0, 2.5, "a borda de baixo da placa")
		_inside(plate[0][1], 0.55, 0.75, "a placa de PARE")
	for plate in seen.get("RoundPlates", []):
		_inside(plate[1], 2.0, 2.5, "a borda de baixo da placa redonda")
	for box in seen.get("Poles", []):
		if absf(box[0][0] - 0.45) < 0.02 and box[1] < 0.05:
			_inside(box[0][1], 0.85, 1.15, "a lixeira")
	for crown in seen.get("Crowns", []): # a copa junto da fachada não entra nela
		for wall: Vector2i in walls:
			check(not crown[2].intersects(AABB(Vector3(wall.x, 0, wall.y), Vector3(1, 9, 1))), "copa dentro da parede em %s" % wall)
	street.free()


func _building(name: String, floors: int, wide := 8, deep := 6) -> Node3D:
	var at := Vector2i(10, 10)
	var walls: Array = []
	var doors: Array = []
	var ground: Array = []
	for y in deep:
		for x in wide:
			var cell := Vector2i(x, y)
			ground.append({"cell": cell, "material": 1})
			for d: Vector2i in [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]:
				var n := cell + d
				if Rect2i(0, 0, wide, deep).has_point(n):
					continue
				var open := cell == Vector2i(wide / 2, deep - 1) and d == Vector2i(0, 1)
				(doors if open else walls).append({"a": cell.min(n), "b": cell.max(n), "material": 2 if open else 1})
	var renderer := Renderer.new()
	renderer._store = Streets.new()
	for x in range(0, 40):
		renderer._store.roads[Vector2i(x, 17)] = {"avenue": "c"}
	var info := {"id": 3, "type": 9, "cell": at, "floors": floors, "orientation": 0, "footprint": ground, "walls": walls, "doors": doors}
	var node: Node3D = renderer._assemble(info, {"function": "workplace", "type_name": name, "location_type_name": name})
	renderer.free()
	return node


## As peças que avançam sobre a calçada (além do degrau e da soleira): [embaixo, quanto sai, peça], em metros.
func _over(node: Node3D, front: float, least := 0.45, knee := 0.0) -> Array:
	var out := []
	for piece in node.find_children("*", "MeshInstance3D", true, false):
		if knee > 0.0 and piece.get_meta("part", "") == "Lamp": # o globo fica no poste, que nasce do chão
			continue
		for surface in piece.mesh.get_surface_count():
			var low := INF
			var far := 0.0
			var foot := INF
			for point: Vector3 in piece.mesh.surface_get_arrays(surface)[Mesh.ARRAY_VERTEX]: # ponto a ponto: a cidade pequena junta as peças da mesma cor numa malha
				var at: Vector3 = piece.transform * point * Grid.cell_meters
				foot = minf(foot, at.y)
				if at.y > 0.8 and at.z > front * Grid.cell_meters + least: # o que fica rente à parede (cartaz, poste da barbearia) não conta
					low = minf(low, at.y)
					far = maxf(far, at.z - front * Grid.cell_meters)
			if low < INF and foot >= knee: # com `knee`, o que nasce do chão (poste, coluna, degrau) se vê e se contorna
				out.append([low, far, "%s %s" % [piece.name, piece.get_meta("part", "")]])
	return out


func test_the_shop_front_clears_the_head_of_who_walks_by() -> void:
	var era = Look.era
	Look.era = "modern"
	Grid.floor_meters = 3.0 # o andar do motor (ADR-0052)
	for floors: int in [1, 2, 3, 4, 7, 30]:
		for name: String in ["Padaria Aurora", "Cinema Aurora", "Hotel Aurora"]:
			Country.small = false
			var node := _building(name, floors)
			var what := "%s de %d" % [name, floors]
			var over := _over(node, 16.0)
			check(not over.is_empty(), what + ": tem toldo ou marquise")
			for piece in _over(node, 16.0, 0.12, 0.8): # do joelho à cabeça, o que não nasce do chão sai no máximo um palmo da parede
				check(piece[0] >= HEAD or piece[1] <= 0.25, "%s: %s a %.2f m do chão sai %.2f m da parede" % [what, piece[2], piece[0], piece[1]])
			for piece in over:
				check(piece[0] >= HEAD, "%s: %s a %.2f m sobre a calçada" % [what, piece[2], piece[0]])
				check(piece[1] <= 1.25, "%s: avança %.2f m sobre a calçada de 1,5 m" % [what, piece[1]])
			var glass: Array = node.find_children("ShopWindow*", "MeshInstance3D", true, false)
			check(not glass.is_empty(), what + ": tem vitrine")
			for pane in glass:
				var box: AABB = Probe.box_of(pane, pane.transform)
				_inside(box.end.y * Grid.cell_meters, 2.5, 3.6, what + ": o alto da vitrine")
			if floors >= Urban.LOFTY:
				_inside(Urban.ground(floors, "shop") * Grid.cell_meters, 3.5, 4.5, what + ": o pé-direito do térreo")
			var top := 0.0
			for piece in node.find_children("Tower*", "MeshInstance3D", true, false):
				if String(piece.name) == "Tower" or String(piece.name).begins_with("Tower2"):
					top = maxf(top, Probe.box_of(piece, piece.transform).end.y)
			if floors > 1:
				check(absf(top - floors * Grid.floor_height()) < 0.02, what + ": o alto segue o do motor (%.2f)" % top)
			node.free()
	Country.small = true
	for name: String in ["Padaria Aurora", "Café Cinema", "Barbearia"]:
		var node := _building(name, 2)
		for piece in _over(node, 16.0):
			check(piece[0] >= HEAD, "%s da cidade pequena: %s a %.2f m sobre a calçada" % [name, piece[2], piece[0]])
		node.free()
	Look.era = era


func test_the_door_lamp_is_above_the_head_and_below_the_awning() -> void:
	_inside(LampPosts.bulb_y() * Grid.cell_meters, 1.9, 2.3, "o lampião da porta")


func test_vehicles_have_real_sizes() -> void:
	var file := FileAccess.open("res://../../scenarios/catalog/vehicles.json", FileAccess.READ)
	for data in JSON.parse_string(file.get_as_text()).VehicleCatalog:
		if VEHICLES.has(data.id):
			var size: Vector3 = Shape.mesh_of(data).get_aabb().size
			var real: Array = VEHICLES[data.id]
			_inside(size.x, real[0][0], real[0][1], data.id + ": comprimento")
			_inside(size.z, real[1][0], real[1][1] + 0.25, data.id + ": largura com espelhos")
			_inside(size.y, real[2][0], real[2][1], data.id + ": altura")


## Com a rua livre a câmera está a 5,6 m com lente de 90 graus na horizontal; encostada numa parede, no braço e na lente de antes. O corpo não muda de tamanho na tela.
func test_the_lens_does_not_shrink_what_is_behind_the_body() -> void:
	var across := rad_to_deg(2.0 * atan(tan(deg_to_rad(CameraRig.BASE_FOV - CameraRig.OPEN_LENS) / 2.0) * 16.0 / 9.0))
	_inside(across, 75.0, 92.0, "graus na horizontal em 16:9")
	eq(CameraRig.BASE_FOV, 70.0, "a lente de sempre fora da 3ª pessoa de rua")
	var open := _camera([])
	var near := _camera([[1, AABB(Vector3(-20, 0, Grid.units(4.9)), Vector3(40, 20, 4))]])
	check(open[0] > near[0] + Grid.units(0.8), "livre, mais longe que com a parede atrás (%.2f e %.2f)" % [open[0], near[0]])
	check(absf(open[1] / near[1] - 1.0) < 0.12, "o corpo ocupa o mesmo tanto da tela (%.3f e %.3f)" % [open[1], near[1]])
	check(near[2] < Grid.units(4.9) - 0.05, "e a câmera não entra na parede (%.2f)" % near[2])


## A lente mais fechada não traz malha mais pesada: a tolerância de detalhe acompanha a lente, e volta com ela.
func test_the_closed_lens_keeps_the_same_meshes() -> void:
	var rig := CameraRig.new()
	tree.root.add_child(rig)
	rig.set_mode(rig.THIRD)
	rig._lens = 1.0
	rig._apply()
	var grown := tan(deg_to_rad(CameraRig.BASE_FOV) / 2.0) / tan(deg_to_rad(CameraRig.BASE_FOV - CameraRig.OPEN_LENS) / 2.0)
	check(absf(tree.root.mesh_lod_threshold - CameraRig.LOD_PX * grown) < 0.01, "fechada: %.3f" % tree.root.mesh_lod_threshold)
	rig.set_mode(rig.FIRST)
	rig._apply()
	eq(tree.root.mesh_lod_threshold, CameraRig.LOD_PX, "na 1ª pessoa, a de sempre")
	rig.set_mode(rig.THIRD)
	rig._lens = 1.0
	rig._apply()
	rig.free()
	eq(tree.root.mesh_lod_threshold, CameraRig.LOD_PX, "e sem câmera de jogador também")


## [da câmera à cabeça, quanto 1 unidade na altura da cabeça ocupa da tela, z da câmera]
func _camera(boxes: Array) -> Array:
	var rig := CameraRig.new()
	var body := Node3D.new()
	rig.add_child(body)
	rig.blockers = func() -> Array: return boxes
	rig.pitch = 0.0
	rig.yaw = 0.0
	rig.set_mode(rig.THIRD)
	rig.follow(body)
	for i in 400:
		rig._process(0.016)
	var at: Vector3 = rig._last_xf.origin
	var away := at.distance_to(Vector3(0, at.y, 0))
	var out := [away, 1.0 / (2.0 * away * tan(deg_to_rad(rig.camera.fov) / 2.0)), at.z]
	rig.free()
	return out


## O recuo da câmera pode deixar um poste ou uma placa diante do olho: eles se abrem, como a árvore (`arm_veil.gd`).
func test_the_pole_between_the_lens_and_the_body_opens() -> void:
	var layer := Avenue.new()
	tree.root.add_child(layer)
	for glowing in [false, true]:
		await layer._scatter("Poles", BoxMesh.new(), [[Transform3D.IDENTITY, Color.GRAY], [Transform3D(Basis(), Vector3(20, 0, 2)), Color.RED]], glowing)
	var whole := func(child: MultiMeshInstance3D) -> bool: return child.material_override is StandardMaterial3D and (child.get_node_or_null("Opened") == null or not child.get_node("Opened").visible)
	# sem placa o Godot não guarda a transformação da peça (`get_instance_transform` devolve sempre a identidade): a prova é a conta que o bloco grava; com placa, também o gravado
	var drawn := func(child: MultiMeshInstance3D, i: int) -> bool:
		var at: Transform3D = Avenue.in_block(child.get_meta("home"), child.get_meta("opened", PackedInt32Array()), i)
		if DisplayServer.get_name() != "headless":
			check(child.multimesh.get_instance_transform(i).is_equal_approx(at), "o bloco desenha a conta")
		return at.basis.x.length() > 0.999
	var eye := Camera3D.new()
	tree.root.add_child(eye)
	eye.make_current()
	Avenue.Veil.tell(3.0)
	eye.position = Vector3(300, 2, 0)
	layer._veil_near()
	check(layer.get_children().all(whole), "a 300 do olho, o material de sempre: nada se recorta")
	eye.position = Vector3(2, 2, 2)
	layer._veil_near()
	var seen := 0
	for child: MultiMeshInstance3D in layer.get_children():
		seen += 1
		check(child.material_override is StandardMaterial3D, "o bloco continua no material de sempre")
		var apart: MultiMeshInstance3D = child.get_node("Opened")
		check(apart.visible and apart.material_override is ShaderMaterial and apart.material_override.shader.code.contains(Avenue.Veil.CUT), "o poste diante do olho se abre")
		eq(apart.multimesh.instance_count, 1, "só ele: o outro, a 18, não")
		check(not drawn.call(child, 0), "e não fica desenhado duas vezes")
		check(drawn.call(child, 1), "o de longe segue no bloco")
	eye.position = Vector3(300, 2, 0)
	layer._veil_near()
	check(layer.get_children().all(whole), "o olho foi embora: fechado")
	for child: MultiMeshInstance3D in layer.get_children():
		check(drawn.call(child, 0), "e de volta ao bloco")
	eq(seen, 2, "o aceso e o apagado")
	Avenue.Veil.tell(0.0)
	eye.free()
	layer.free()


## A câmera não vai e vem: parada na esquina ela para; andando rente a uma fileira de casas com vãos ela não respira a cada vão.
func test_the_camera_does_not_sway_at_the_corner_nor_along_the_houses() -> void:
	var house := func(id: int, x: float, z: float, wide: float) -> Array:
		var box := AABB(Vector3(x, 0, z), Vector3(wide, 4, 6))
		return [id, box, box.grow(Grid.units(0.3)), []]
	var corner := [house.call(1, 0.0, 0.0, 8.0)]
	var worst := 0.0
	for spot: Vector3 in [Vector3(-0.6, 0, -0.6), Vector3(-1.5, 0, -1.5), Vector3(-0.6, 0, 2), Vector3(-2.5, 0, 0.5), Vector3(-3.4, 0, -1)]:
		for turn in range(0, 360, 15):
			var run := _walk(corner, spot, spot, deg_to_rad(turn), 360, 300)
			worst = maxf(worst, run[0])
			if run[0] > 0.03:
				check(false, "parado em %s, olhar a %d°: a câmera anda %.2f m sozinha" % [spot, turn, run[0]])
	check(worst <= 0.03, "parado na esquina (%.3f m)" % worst)
	var row: Array = []
	for i in 8:
		row.append(house.call(i, i * 9.0, 0.0, 6.0)) # vãos de 3 células (4,5 m)
	for away: float in [0.7, 2.0, 3.0]:
		for turn in range(0, 360, 30):
			var run := _walk(row, Vector3(-4, 0, -away), Vector3(66, 0, -away), deg_to_rad(turn), 3000, 0)
			check(run[1] <= 2, "andando a %.1f da fileira, olhar a %d°: a câmera vai e volta %d vezes" % [away, turn, run[1]])


## [quanto a distância da câmera varia (m), quantas vezes ela vai e volta mais de 0,5 m] de `skip` em diante, com o corpo indo de `from` a `to`.
func _walk(boxes: Array, from: Vector3, to: Vector3, turn: float, frames: int, skip: int) -> Array:
	var rig := CameraRig.new()
	var body := Node3D.new()
	rig.add_child(body)
	body.position = from
	rig.blockers = func() -> Array: return boxes
	rig.pitch = deg_to_rad(-10.0)
	rig.yaw = turn
	rig.set_mode(rig.THIRD)
	rig.follow(body)
	var low := INF
	var high := -INF
	var mark := -1.0
	var heading := 0
	var turns := 0
	for i in frames:
		body.position = from.lerp(to, float(i) / frames)
		rig._process(0.016)
		if i < skip:
			continue
		var wide: float = rig._wide * CameraRig.OPEN_M
		low = minf(low, wide)
		high = maxf(high, wide)
		if mark < 0.0:
			mark = wide
		elif absf(wide - mark) > 0.5 or heading != 0 and int(signf(wide - mark)) == heading:
			var now := int(signf(wide - mark))
			if now != heading and heading != 0:
				turns += 1
			heading = now
			mark = wide
	rig.free()
	return [high - low, turns]


## O letreiro fica entre a vitrine e a janela do andar de cima, e ainda se lê; cada casa mostra atrás do vidro o que ela é.
func test_the_sign_leaves_the_upper_windows_free_and_the_glass_shows_the_trade() -> void:
	Grid.floor_meters = 3.0
	for floors: int in [1, 2, 3, 4, 7, 30]:
		var story := Grid.floor_height() if floors < Urban.LOFTY else (Grid.floor_height() * 4.0 - Urban.ground(floors, "shop")) / 3.0
		for kind: String in ["shop", "marquee", "hotel", "press"]:
			var high: float = Urban.sign_high(floors, kind)
			check(Urban.sign_low(floors, kind) + high < Urban.ground(floors, kind) + story * Urban.SILL, "%s de %d: o letreiro abaixo do peitoril" % [kind, floors])
			check(high >= (0.25 if floors == 1 else 0.44), "%s de %d: letreiro de %.2f m" % [kind, floors, high * Grid.cell_meters])
	var inside := func(name: String, kind: String) -> int: return Urban.vitrine({"urban": {"kind": kind, "name": name}}).get_shader_parameter("inside")
	eq(inside.call("Padaria Aurora", "shop"), 0, "a loja, mercadoria")
	eq(inside.call("Teatro Municipal", "marquee"), 1, "o teatro, cartazes")
	eq(inside.call("Banco da Baía", "bank"), 2, "o banco, o saguão")


## A 1ª pessoa não recua, então não fecha a lente: 70 graus na rua e dentro de casa; e a 3ª, ao virar 1ª, chega lá.
func test_the_first_person_keeps_its_lens() -> void:
	for boxes: Array in [[], [[1, AABB(Vector3(-3, 0, -3), Vector3(6, 4, 6))]]]:
		for from_third in [false, true]:
			var rig := CameraRig.new()
			var body := Node3D.new()
			rig.add_child(body)
			rig.blockers = func() -> Array: return boxes
			if from_third:
				rig.set_mode(rig.THIRD)
			else:
				rig.set_mode(rig.FIRST)
			rig.follow(body)
			for i in 200:
				rig._process(0.016)
			rig.set_mode(rig.FIRST)
			for i in 100:
				rig._process(0.016)
			check(is_equal_approx(rig.camera.fov, 70.0), "%d prédios, vindo da 3ª %s: %.1f graus" % [boxes.size(), from_third, rig.camera.fov])
			rig.free()


## O térreo mais alto é do comércio e do prédio público: o de apartamentos e o de fora da avenida ficam com o andar do motor.
func test_only_trade_has_a_tall_ground_floor() -> void:
	Grid.floor_meters = 3.0
	for kind: String in ["", "block", "home"]:
		for floors: int in [1, 4, 30]:
			eq(Urban.ground(floors, kind), Grid.floor_height(), "%s de %d" % [kind, floors])
	check(Urban.ground(4, "hotel") > Grid.floor_height(), "o hotel, sim")
	eq(Urban.ground(3, "shop"), Grid.floor_height(), "a loja baixa, não")


## Ninguém atravessa andando no telhado: na loja de um andar nada do letreiro passa de um palmo acima dele. E o luminoso do hotel encosta na parede.
func test_nothing_to_walk_through_on_the_roof_of_a_low_shop() -> void:
	var era = Look.era
	Look.era = "modern"
	Grid.floor_meters = 3.0
	for name: String in ["Padaria Aurora", "Cinema Aurora", "Hotel Aurora"]:
		for floors: int in [1, 2, 3, 4]:
			var node := _building(name, floors)
			var roof := floors * Grid.floor_height()
			for piece in node.find_children("*", "MeshInstance3D", true, false):
				var box: AABB = Probe.box_of(piece, piece.transform)
				var part := String(piece.get_meta("part", ""))
				if floors == 1 and part == "Trim":
					check(box.end.y <= roof + Grid.units(0.2), "%s: %s sobe %.2f m do telhado" % [name, piece.name, (box.end.y - roof) * Grid.cell_meters])
				if part == "TowerNeon":
					check(box.position.y < roof - box.size.y * 0.5, "%s de %d: o luminoso fica na parede" % [name, floors])
			node.free()
	Look.era = era


## O semáforo sobre a pista deixa passar o ônibus e o caminhão; o do poste, quem anda.
func test_the_traffic_light_hangs_above_the_truck() -> void:
	var layer := Avenue.new()
	for x in range(-20, 24):
		for z in range(-20, 24):
			var on_x := z >= 0 and z < 4
			var on_z := x >= 0 and x < 4
			if on_x or on_z:
				layer.kinds[Vector2i(x, z)] = "a"
			elif z in [-1, 4] or x in [-1, 4]:
				layer.kinds[Vector2i(x, z)] = "c"
	layer.plan = await Avenue.plan_of(layer.kinds)
	var boxes: Array = []
	var plates := {"stop": [], "word": [], "round": [], "speed": [], "red": [], "crown": [], "trunk": []}
	for spot in layer._corners():
		layer._signal(boxes, plates, spot)
	var heads := 0
	for piece in boxes:
		if piece[1] != Color("1d2023"):
			continue
		heads += 1
		var at: Transform3D = piece[0]
		var low := (at.origin.y - at.basis.get_scale().y / 2.0 - Grid.lift_at(at.origin.x, at.origin.z)) * Grid.cell_meters
		var over := Rect2(0, -20, 4, 44).has_point(Vector2(at.origin.x, at.origin.z)) or Rect2(-20, 0, 44, 4).has_point(Vector2(at.origin.x, at.origin.z))
		_inside(low, 4.5 if over else 2.1, 5.8 if over else 3.0, "a caixa do semáforo %s" % ("sobre a pista" if over else "no poste"))
	eq(heads, 8, "quatro chegadas, duas caixas cada")
	layer.free()


## #1505: dentro do vagão a câmera tem o braço e a lente de sempre: o recuo da rua a poria fora dele.
func test_the_camera_in_the_train_does_not_step_back() -> void:
	var rig := CameraRig.new()
	var body := Node3D.new()
	rig.add_child(body)
	rig.blockers = func() -> Array: return []
	rig.set_mode(rig.THIRD)
	rig.follow(body)
	for i in 100:
		rig._process(0.016)
	check(rig.open_arm() > 0.0, "na rua, recua")
	var room := AABB(Vector3(-1, 0, -4), Vector3(2, 1.6, 8))
	for i in 10:
		rig.ride(Vector3(0, 0.1, 0), Transform3D.IDENTITY, room, 0.0, 0.016)
	eq(rig.open_arm(), 0.0, "no vagão, não")
	check(is_equal_approx(rig.camera.fov, 70.0) or rig.blending(), "a lente de sempre (%.1f)" % rig.camera.fov)
	for turn in 8:
		rig.yaw = turn * PI / 4.0
		for i in 60:
			rig.ride(Vector3(0, 0.1, 0), Transform3D.IDENTITY, room, 0.0, 0.016)
		check(room.has_point(rig._last_xf.origin), "olhar a %d°: a câmera está no vagão (%s)" % [turn * 45, rig._last_xf.origin])
	rig.free()


## A avenida do motor: 8 de pista e 2 de calçada de cada lado. Cruzada por uma rua de 4, o semáforo pende sobre a faixa (fora das vagas), e árvore, poste e placa ficam na calçada.
func test_the_avenue_furniture_follows_its_width() -> void:
	var cells := {}
	for x in range(-40, 48):
		for z in range(-20, 24):
			if x >= 0 and x < 8 or z >= 0 and z < 4:
				cells[Vector2i(x, z)] = {"avenue": "a"}
			elif x in [-2, -1, 8, 9] or z in [-1, 4]:
				cells[Vector2i(x, z)] = {"avenue": "c"}
	var street := Avenue.new()
	await street.rebuild(cells, {})
	var spots: Array = street._corners()
	eq(spots.size(), 4, "quatro chegadas ao cruzamento")
	for spot in spots:
		eq([int(spot.street.wide), int(spot.cross)], [8, 4] if int(spot.go.x) == 0 else [4, 8], "a largura da rua e a da que ela cruza")
	var hung := 0
	var trees := 0
	for kind: Array in await street.furniture({}):
		for piece: Array in kind[2]:
			var box: AABB = piece[0] * (kind[1] as Mesh).get_aabb()
			var foot := box.get_center()
			var low := box.position.y * Grid.cell_meters
			var drive: bool = String(cells.get(Vector2i(floori(foot.x), floori(foot.z)), {}).get("avenue", "")) == "a"
			if kind[0] == "Trunks":
				trees += 1
				check(not drive, "árvore na pista em %s" % foot)
			elif low < 1.0:
				check(not drive, "%s na pista em %s" % [kind[0], foot])
			if kind[0] == "Poles" and low > 4.4 and foot.x > 0.0 and foot.x < 8.0 and absf(box.size.x - 0.24) < 0.05 and box.size.y > 0.4:
				hung += 1
				check(minf(foot.x, 8.0 - foot.x) > 1.7, "o semáforo pende sobre a faixa, não sobre a vaga: %.2f" % foot.x)
	check(hung >= 2, "há semáforo nos dois sentidos da avenida (%d)" % hung)
	check(trees > 0, "a avenida tem árvore")
	street.free()
