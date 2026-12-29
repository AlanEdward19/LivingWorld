extends "res://tests/test_base.gd"
## #1181: a viagem na tela: quem joga vê só o que alguém daqui saberia, quem administra vê tudo e manda, a câmera segue da estrada até a
## queda, e sem nave no céu não existe nó nenhum.

const Kit := preload("res://tests/cosmos_kit.gd")
const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const Voyage := preload("res://Scenes/cosmos/cosmos_voyage.gd")
const Sample := preload("res://Scenes/cosmos/cosmos_sample.gd")
const Craft := preload("res://Scenes/cosmos/cosmos_craft.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Host := preload("res://Scenes/cosmos/cosmos_host.gd")
const Rig := preload("res://Scenes/camera_rig.gd")
const Grid := preload("res://Scenes/grid.gd")
const NOW := 1.0e10


func _drop(v: Node) -> void:
	var data = v.data
	v.queue_free()
	await tree.process_frame
	data.close()


func _send(v: Node, lights: Dictionary, voyages := {}) -> void:
	var read := Read.new()
	v.data.lights = Voyage.lights(read, lights)
	v.data.overseen = Voyage.voyages(read, voyages) if not voyages.is_empty() else []
	v.data.underway = v.data.overseen.size()
	eq(read.errors, [] as Array[String], "o exemplo é lido sem erro")
	v.data._pick_crafts()


func _run(v: Node, seconds: float) -> void:
	for _i in int(seconds / Kit.DT):
		v.step(Kit.DT)


func test_without_a_craft_there_is_no_node_and_no_panel() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, Scale.SYSTEM)
	eq(v.craft, null, "nenhuma camada")
	eq(v.hud._oversee, null, "quem joga não tem o botão")
	eq(v.hud.orders, null)
	var nodes: int = v.find_children("*", "", true, false).size()
	var draws: int = v.draw_count()
	_send(v, Sample.lights(NOW, true))
	v.step(Kit.DT)
	check(v.craft != null and v.draw_count() > draws, "com ela, a camada nasce")
	_send(v, {"timeMs": NOW, "lights": []})
	await tree.process_frame
	v.step(Kit.DT)
	eq(v.craft, null, "e morre com a última")
	eq(v.find_children("*", "", true, false).size(), nodes, "os mesmos nós de antes")
	eq(v.draw_count(), draws, "e os mesmos desenhos")
	await _drop(v)


func test_a_player_sees_only_a_light_and_an_observatory_tells_how_far() -> void:
	var v = await Kit.view(tree)
	_send(v, Sample.lights(NOW), Sample.voyages(NOW))
	Kit.put(v, Scale.SYSTEM)
	v.choose({"kind": "craft", "id": "light-7"})
	var text: String = v.hud.card.text()
	check(text.contains("Um brilho novo no céu") and text.contains("Visto há"), text)
	for secret in ["Mundo de Cinza", "Chega em", "Falta", "Combustível", "Casco"]:
		check(not text.contains(secret), "a olho nu ninguém sabe: " + secret)
	check(not v.craft._nodes["light-7"].path.visible, "nem o trajeto")
	_send(v, Sample.lights(NOW, true))
	v.step(Kit.DT)
	text = v.hud.card.text()
	check(text.contains("Chega em") and text.contains("Falta"), "medida, a ficha aberta já diz quando: " + text)
	check(not text.contains("Mundo de Cinza") and not text.contains("Combustível"), "mas não quem vem")
	check(v.craft._nodes["light-7"].path.visible, "e o trajeto aparece")
	await _drop(v)


func test_the_camera_follows_from_far_until_the_map_cell() -> void:
	var v = await Kit.view(tree)
	var eta: float = NOW + 0.02 * Voyage.YEAR_MS
	_send(v, {"timeMs": NOW, "lights": []}, Sample.voyages(NOW))
	v.data.give = func(_path: String, _body: Dictionary) -> Dictionary: return {}
	v.data.oversee(true)
	var fell := ({"id": "arrival-craft-0", "kind": "arrival", "warning_ms": eta, "start_ms": eta, "end_ms": eta, "body": "", "source": "", "type": "", "name": "", "at": PackedFloat64Array(), "data": {"cell": [12, 7]}, "strength": 0.0, "lat": 0.0, "lon": 0.0, "magnitude": 0.0, "radiant": Vector3.ZERO, "crater_m": 0.0, "aurora_lat": 1.0})
	v.data.fetch = func(_path: String) -> Dictionary: return {"status": 500}
	Kit.put(v, Scale.SYSTEM)
	v.choose({"kind": "craft", "id": "craft-0"})
	check(v.hud.card.text().contains("Mundo de Cinza"), "quem administra sabe de onde vem")
	_run(v, 6.0)
	var far: float = v.camera.height
	var last := Kit.shot(v.camera)
	var worst := 0.0
	var ended := [false]
	v.closed.connect(func() -> void: ended[0] = true)
	for i in 1600: # os últimos dias em 23 segundos de tela
		v.host.time_ms = lerpf(NOW, eta, minf(i / 900.0, 1.0)) if i < 900 else eta + 1.0
		if i == 960: # o motor só diz onde depois de derrubá-la
			eq(v.host.aimed, Vector2i(-1, -1), "antes disso a câmera espera no planeta")
			v.data.events.append(fell)
		v.step(Kit.DT)
		if ended[0]:
			break
		var now := Kit.shot(v.camera)
		worst = maxf(worst, Kit.jump(last, now).zoom)
		last = now
		if i < 880:
			check(v.craft.seen.has("craft-0"), "sempre na tela (quadro %d)" % i)
	check(ended[0], "a descida termina no mapa")
	check(far > v.model.scale.height(Scale.PLANET) * 10.0, "começou longe")
	eq(v.host.aimed, Vector2i(12, 7), "sobre a célula da queda")
	check(worst < 0.2, "sem salto de zoom (%.3f décadas num quadro)" % worst)
	await _drop(v)


func test_who_only_plays_also_ends_where_the_light_fell() -> void:
	var v = await Kit.view(tree)
	_send(v, Sample.lights(NOW))
	Kit.put(v, 1.2)
	v.choose({"kind": "craft", "id": "light-7"})
	_run(v, 2.0)
	v.data.fetch = func(_path: String) -> Dictionary: return {"status": 500}
	_send(v, {"timeMs": NOW + 3.6e6, "lights": []})
	v.data.events.append({"id": "arrival-x", "kind": "arrival", "warning_ms": NOW - 7.2e6, "start_ms": NOW, "end_ms": NOW, "body": "", "source": "", "type": "", "name": "", "at": PackedFloat64Array(), "data": {"cell": [3, 4]}, "strength": 0.0, "lat": 0.0, "lon": 0.0, "magnitude": 0.0, "radiant": Vector3.ZERO, "crater_m": 0.0, "aurora_lat": 1.0})
	v.step(Kit.DT)
	eq(v.host.aimed, Vector2i(3, 4), "a luz sumiu e a câmera desce onde ela caiu")
	await _drop(v)


## A nave seguida acaba de cair na célula (12, 7), com a câmera ainda no planeta. `town`: a vila à vista dali.
func _fallen(town: String) -> Node:
	var v = await Kit.view(tree)
	_send(v, Sample.lights(NOW))
	Kit.put(v, 1.0)
	v.host.town = town
	v.choose({"kind": "craft", "id": "light-7"})
	v.step(Kit.DT)
	v.data.fetch = func(_path: String) -> Dictionary: return {"status": 500}
	_send(v, {"timeMs": NOW + 3.6e6, "lights": []})
	v.data.events.append({"id": "arrival-x", "kind": "arrival", "warning_ms": NOW - 7.2e6, "start_ms": NOW, "end_ms": NOW, "body": "", "source": "", "type": "", "name": "", "at": PackedFloat64Array(), "data": {"cell": [12, 7]}, "strength": 0.0, "lat": 0.0, "lon": 0.0, "magnitude": 0.0, "radiant": Vector3.ZERO, "crater_m": 0.0, "aurora_lat": 1.0})
	return v


## Anda até a vista fechar (ou `seconds`); devolve se fechou.
func _to_the_ground(v: Node, seconds := 20.0) -> bool:
	var ended := [false]
	v.closed.connect(func() -> void: ended[0] = true)
	for _i in int(seconds / Kit.DT):
		v.step(Kit.DT)
		if ended[0]:
			return true
	return false


func test_a_fall_far_from_any_town_waits_for_none() -> void:
	var v = await _fallen("")
	v.host.built = false
	check(await _to_the_ground(v), "chega sem esperar cidade")
	eq([v.host.called, v.host.settled, v.host.aimed], [[], 0, Vector2i(12, 7)], "nem pede, nem enquadra uma")
	eq(v.camera.map_offset, Vector2(12, 7), "a descida acaba na queda")
	await _drop(v)


func test_a_fall_by_a_town_shows_it_built_and_keeps_the_fall_in_the_middle() -> void:
	var v = await _fallen("c1")
	var opened: Array = []
	v.arrived_city.connect(func(id: String) -> void: opened.append(id))
	v.host.built = false
	v.host.held.clear()
	_run(v, 5.0)
	eq(v.host.called, ["c1"], "a vila é pedida uma vez, do alto")
	check(v.host.held.all(func(h: Array) -> bool: return h[2]), "o mapa segue coberto enquanto ela monta")
	v.host.built = true
	v.host.aimed = Vector2i(-1, -1)
	check(await _to_the_ground(v), "e a descida termina")
	eq([v.host.settled, v.host.settled_at], [1, Vector2i(12, 7)], "a altura é a da vila, o meio é a queda")
	eq([v.host.aimed, opened], [Vector2i(12, 7), ["c1"]], "no pouso também")
	await _drop(v)


func test_a_town_that_never_comes_leaves_the_fall_on_the_world_map() -> void:
	var v = await _fallen("c1")
	v.host.built = false
	check(await _to_the_ground(v, 35.0), "a espera tem fim")
	eq([v.host.called, v.host.late, v.host.aimed], [["c1", ""], [], Vector2i(12, 7)], "larga a vila e fica com a queda")
	await _drop(v)


func test_who_gives_up_leaves_both_the_fall_and_the_town() -> void:
	for way in ["roda", "esc"]:
		var v = await _fallen("c1")
		v.host.built = false
		_run(v, 5.0)
		var from: float = v.camera.level
		v.host.aimed = Vector2i(-1, -1)
		if way == "roda":
			v.zoom(30.0) # #1376: um clique é 1,18 vez a altura
			_run(v, 2.0)
			check(v.camera.level > from + 0.2, "sobe na hora")
			v.host.built = true
			_run(v, 3.0)
			check(v.camera.level > from + 0.2, "e nada a puxa de volta")
		else:
			var key := InputEventKey.new()
			key.keycode = KEY_ESCAPE
			key.pressed = true
			v._key(key)
			check(await _to_the_ground(v), "Esc volta para casa")
		eq([v.host.called, v.host.settled, v.host.aimed, v.to_city, v.tracking], [["c1", ""], 0, Vector2i(-1, -1), "", {}], way)
		await _drop(v)


func test_who_climbs_while_the_place_is_unknown_is_not_pulled_down_later() -> void:
	var v = await _fallen("")
	var fell: Dictionary = v.data.events.pop_back()
	_run(v, 1.0)
	v.zoom(8.0)
	v.data.events.append(fell)
	_run(v, 3.0)
	eq(v.host.aimed, Vector2i(-1, -1))
	check(v.camera.level > 1.1, "continua no alto (%.2f)" % v.camera.level)
	await _drop(v)


class _Game:
	var rig := Rig.new()
	var store := {"map_size": Vector2i(20, 20), "cities": {"a": {"bounds": Rect2i(0, 0, 3, 3)}, "b": {"bounds": Rect2i(40, 40, 30, 20)}, "c": {"bounds": Rect2i()}}}
	func city_center() -> Vector3: return Vector3(1.5, 0.0, 1.5)


## A mira move a câmera do mapa de verdade: só trocar o alvo a deixava parada onde estava antes da subida.
func test_the_map_is_already_centered_where_it_fell() -> void:
	var game := _Game.new()
	tree.root.add_child(game.rig)
	game.rig.focus(Vector3(9, 0, 9))
	var offset := Host.new(game).aim(Vector2i(3, 4))
	eq(game.rig.position, Grid.to_world(Vector2i(3, 4)), "a queda no meio da vista")
	eq(offset, (Vector2(3.5, 4.5) - Vector2(10, 10)) * Grid.cell_meters)
	for _i in 5:
		game.rig._process(0.1)
	eq(game.rig.position, Grid.to_world(Vector2i(3, 4)), "e um passeio antigo não a tira de lá")
	var host := Host.new(game)
	eq([Vector2i(8, 1), Vector2i(12, 1), Vector2i(30, 50), Vector2i(20, 50)].map(host.town_by), ["a", "", "b", ""], "só a vila que cabe na mesma vista")
	host.settle_city(Vector2i(8, 1))
	eq(game.rig.position, Grid.to_world(Vector2i(8, 1)), "com a vila montada, o meio ainda é a queda")
	host.settle_city()
	eq(game.rig.position, Vector3(1.5, 0.0, 1.5), "sem queda, o meio da cidade")
	game.rig.queue_free()


func test_an_order_shows_the_chance_before_and_after() -> void:
	var v = await Kit.view(tree)
	var sent: Array = []
	var better: Dictionary = Sample.voyages(NOW).voyages[0]
	better.chance = 0.97
	better.fuel = 1.2
	v.data.give = func(path: String, body: Dictionary) -> Dictionary:
		sent.append([path, body])
		return {"status": 200, "body": {"chanceBefore": 0.11, "voyage": better}}
	var ship := Sample.voyages(NOW)
	ship.voyages[0].etaMs = null
	ship.voyages[0].chance = 0.11
	_send(v, {"timeMs": NOW, "lights": []}, ship)
	Kit.put(v, Scale.SYSTEM)
	eq(v.craft, null, "o painel fechado não conta nada")
	v.hud.oversee(true)
	check(v.craft != null and v.hud.orders.visible, "aberto, ela aparece")
	check(v.hud.orders._list.get_child(0).text.contains("11%"), "com a chance de agora")
	await v.hud.orders.give({"kind": "refuel"})
	eq(sent[0][0], "/admin/cosmos/voyages/craft-0/orders")
	eq(sent[0][1], {"kind": "refuel"})
	check(v.hud.orders.said.contains("era 11%") and v.hud.orders.said.contains("agora é 97%"), v.hud.orders.said)
	v.data.give = func(_p: String, _b: Dictionary) -> Dictionary: return {"status": 400, "body": {"error": "voyage: não está em curso"}}
	await v.hud.orders.give({"kind": "repair"})
	check(v.hud.orders.said.contains("não está em curso"), "a recusa do motor é dita")
	v.hud.oversee(false)
	eq(v.data.crafts, [], "fechado, volta a só o que se vê daqui")
	_send(v, {"timeMs": NOW, "lights": []})
	eq(v.hud._oversee, null, "e sem viagem nenhuma nem o botão existe")
	await _drop(v)


## O céu cheio de quem administra: 32 naves, painel aberto, numa tela de 1280×720.
func _full_sky(level: float) -> Node:
	var v = await Kit.view(tree)
	tree.root.size = Vector2i(1280, 720)
	tree.root.content_scale_size = Vector2i(1280, 720) # a interface também: é o caso mais apertado
	v.data.give = func(_p: String, _b: Dictionary) -> Dictionary: return {}
	_send(v, {"timeMs": NOW, "lights": []}, Sample.fleet(NOW, 32))
	v.hud.oversee(true)
	Kit.put(v, level)
	return v


func test_with_32_voyages_the_list_scrolls_and_the_orders_stay_in_sight() -> void:
	var before := [tree.root.size, tree.root.content_scale_size]
	var v = await _full_sky(Scale.SYSTEM)
	var orders = v.hud.orders
	var settle := func() -> void:
		for _i in 6:
			v.step(Kit.DT)
			await tree.process_frame
	await settle.call()
	var screen := Rect2(Vector2.ZERO, v.hud.size)
	eq(v.hud.size, Vector2(1280, 720))
	for id in ["craft-31", "craft-0", "craft-17"]:
		v.choose({"kind": "craft", "id": id})
		orders.said = "Abastecer: a chance de chegar era 11% e agora é 97%. Chega em 7,3 dias. " + id
		orders.fill()
		await settle.call()
		check(screen.encloses(orders.get_global_rect()), "o painel cabe na tela: %s" % orders.get_global_rect())
		for button in orders._buttons + [orders._hazard, orders._note]:
			check(screen.encloses(button.get_global_rect()) and button.is_visible_in_tree(), "à vista: %s" % button.get_global_rect())
		var on: Array = orders._list.get_children().filter(func(b: Button) -> bool: return b.button_pressed)
		eq([orders.picked, on.size()], [id, 1], "a lista marca a escolhida")
		check(orders._scroll.get_global_rect().grow(1.0).encloses(on[0].get_global_rect()), "e ela está à vista: %s em %s" % [on[0].get_global_rect(), orders._scroll.get_global_rect()])
	check(orders._scroll.size.y < orders._list.size.y, "o resto se vê rolando")
	orders._scroll.scroll_vertical = 0
	orders.fill()
	await settle.call()
	eq(orders._scroll.scroll_vertical, 0, "uma leitura nova não tira a lista de onde se rolou")
	_send(v, {"timeMs": NOW, "lights": []}, Sample.voyages(NOW))
	await settle.call()
	check(orders._scroll.size.y >= orders._list.size.y, "com uma só, nada rola")
	tree.root.size = before[0]
	tree.root.content_scale_size = before[1]
	await _drop(v)


func test_only_the_chosen_and_the_pointed_craft_show_the_whole_way() -> void:
	var before := [tree.root.size, tree.root.content_scale_size]
	var v = await _full_sky(Scale.SYSTEM)
	v.hud.orders.pick("craft-3")
	v.craft.chosen = "craft-5"
	var whole := func() -> Array:
		var out: Array = []
		for id in v.craft._nodes:
			var path = v.craft._nodes[id].path
			if path.visible and path.material_override.get_shader_parameter("trail") > 3.9:
				out.append(id)
		return out
	for level in [Scale.PLANET, Scale.SYSTEM, 2.4]:
		Kit.put(v, level)
		_run(v, 0.5)
		eq(whole.call(), ["craft-3", "craft-5"], "nível %.1f" % level)
		for id in v.craft._nodes:
			var path = v.craft._nodes[id].path
			if id in ["craft-3", "craft-5"] or not path.visible:
				continue
			check(level > Scale.PLANET, "perto do planeta, o das outras some")
			check(path.material_override.get_shader_parameter("presence") <= Craft.FAINT, "fraco")
			eq(path.material_override.get_shader_parameter("trail"), Craft.TRAIL, "e curto")
	v.craft.chosen = ""
	_run(v, 0.5)
	eq(whole.call(), ["craft-3"], "tirou o cursor, volta a um só")
	tree.root.size = before[0]
	tree.root.content_scale_size = before[1]
	await _drop(v)


func test_a_craft_behind_the_planet_has_no_name_and_no_click() -> void:
	var v = await Kit.view(tree)
	_send(v, Sample.lights(NOW))
	Kit.put(v, Scale.PLANET)
	var id: String = v.data.universe.body
	var way: Vector3 = v.data.crafts[0].way
	var named := func() -> bool: return v.hud.labels.any(func(l: Dictionary) -> bool: return l.text == "Brilho novo")
	var planet: Vector3 = v.bodies.on_screen[id].way
	for side in [1.0, -1.0]: # a luz do outro lado do planeta, e a luz entre ele e a câmera
		v.data.crafts[0].way = (planet * side + v.camera.basis.x * 0.05).normalized()
		v.step(Kit.DT)
		var s: Dictionary = v.craft.seen["light-7"]
		check(s.at.distance_to(v.bodies.on_screen[id].at) < v.bodies.on_screen[id].px, "na tela, em cima do disco")
		eq([s.show > 0.2, named.call(), v.pick(s.at).get("kind", "") == "craft"], [side < 0.0, side < 0.0, side < 0.0], "atrás" if side > 0.0 else "na frente")
	v.data.crafts[0].way = way
	await _drop(v)


func test_a_name_needs_a_light_that_can_be_seen_and_told_apart() -> void:
	var before := [tree.root.size, tree.root.content_scale_size]
	var v = await _full_sky(Scale.PLANET)
	var names := func() -> Array: return v.hud.labels.filter(func(l: Dictionary) -> bool: return l.text.begins_with("Nave de")).map(func(l: Dictionary) -> String: return l.text)
	eq(names.call(), [], "junto do planeta, as que estão a semanas daqui não têm brilho nem nome")
	Kit.put(v, Scale.SYSTEM)
	check(names.call().size() > 3, "no sistema, têm")
	v.hud.orders.pick("craft-9")
	Kit.put(v, 2.4)
	eq(names.call(), [Voyage.label(v.craft_of("craft-9"), v.now_ms)], "das estrelas são um ponto só: fica o nome da escolhida")
	tree.root.size = before[0]
	tree.root.content_scale_size = before[1]
	await _drop(v)


func test_names_never_cover_each_other_nor_another_point() -> void:
	var before := [tree.root.size, tree.root.content_scale_size]
	var v = await _full_sky(Scale.SYSTEM)
	var font: Font = v.hud.get_theme_default_font()
	var box := func(l: Dictionary) -> Rect2: return Rect2(l.at - Vector2(0.0, 14.0), Vector2(font.get_string_size(l.text, HORIZONTAL_ALIGNMENT_LEFT, -1, 15).x, 18.0))
	for level in [Scale.SYSTEM, 2.2, 2.4]:
		for id in ["craft-4", "craft-9"]:
			v.hud.orders.picked = id
			Kit.put(v, level)
			var name: String = Voyage.label(v.craft_of(id), v.now_ms)
			var seen: Dictionary = v.craft.seen.get(id, {"show": 0.0})
			for a in v.hud.labels.size():
				var l: Dictionary = v.hud.labels[a]
				for b in range(a + 1, v.hud.labels.size()):
					check(not box.call(l).intersects(box.call(v.hud.labels[b])), "%s sobre %s" % [l.text, v.hud.labels[b].text])
				if l.strong:
					continue
				for other in v.craft.seen:
					if v.craft.seen[other].show >= 0.2 and Voyage.label(v.craft_of(other), v.now_ms) != l.text:
						check(not box.call(l).has_point(v.craft.seen[other].at), "%s tapa a nave %s" % [l.text, other])
			if seen.show > 0.2 and Rect2(140, 130, 640, 480).has_point(seen.at):
				check(v.hud.labels.any(func(l: Dictionary) -> bool: return l.strong and l.text == name), "a escolhida tem nome (%s, nível %.1f)" % [id, level])
	var first: Array = v.hud.labels.duplicate(true)
	v.data.crafts.reverse()
	v.step(0.0)
	eq(v.hud.labels.map(func(l: Dictionary) -> String: return l.text), first.map(func(l: Dictionary) -> String: return l.text), "a ordem da lista não troca os nomes")
	tree.root.size = before[0]
	tree.root.content_scale_size = before[1]
	await _drop(v)


func test_the_card_the_name_and_the_answer_tell_the_same_hour_between_two_readings() -> void:
	var v = await Kit.view(tree)
	v.host.time_ms = NOW
	var ship := Sample.voyages(NOW)
	v.data.give = func(_p: String, _b: Dictionary) -> Dictionary: return {"status": 200, "body": {"chanceBefore": 0.11, "voyage": ship.voyages[0]}}
	_send(v, {"timeMs": NOW, "lights": []}, ship)
	Kit.put(v, Scale.SYSTEM)
	v.hud.oversee(true)
	v.choose({"kind": "craft", "id": "craft-0"})
	await v.hud.orders.give({"kind": "ensure"})
	_run(v, 1.0)
	var eta: float = v.craft_of("craft-0").eta_ms
	var last := ""
	var rows: Array = v.hud.card._rows.get_children()
	for left in [3.0 * 8.64e7, 1.84 * 3.6e6, 47.9 * 60000.0, -60000.0]: # o relógio corre e o servidor não é relido
		v.host.time_ms = eta - left
		v.now_ms = v.host.time_ms
		v.hud.follow(0.0)
		var said: String = Voyage.until(v.craft_of("craft-0"), v.now_ms)
		check(said != last, "o tempo que falta mudou: " + said)
		check(Voyage.label(v.craft_of("craft-0"), v.now_ms).ends_with(" · " + said), "o nome")
		check(v.hud.card.text().contains("Chega em\n" + said + "\n"), "a ficha: " + v.hud.card.text())
		check(v.hud.card.text().contains("Falta\n" + v.hud.card.Text.length(Voyage.left_at(v.craft_of("craft-0"), v.now_ms) * M.LIGHT_YEAR) + "\n"), "e a distância")
		check(v.hud.orders._note.text.ends_with("Chega em %s." % said), "a resposta da ordem: " + v.hud.orders._note.text)
		last = said
	eq(last, "instantes", "passada a hora, não volta a contar para cima")
	eq(v.hud.card._rows.get_children(), rows, "sem refazer a ficha a cada quadro")
	await _drop(v)


func test_something_that_happens_in_view_is_marked_unless_effects_are_calm() -> void:
	var v = await Kit.view(tree)
	v.data.give = func(_p: String, _b: Dictionary) -> Dictionary: return {}
	var ship := Sample.voyages(NOW)
	_send(v, {"timeMs": NOW, "lights": []}, ship)
	v.data.oversee(true)
	Kit.put(v, Scale.SYSTEM)
	var ring := func() -> float: return v.craft._nodes["craft-0"].craft.material_override.get_shader_parameter("ring")
	eq(ring.call(), 0.0)
	ship.voyages[0].moments.append({"atMs": NOW, "kind": "fuelOut", "hull": 0, "fuel": 0, "supportYears": 0, "health": 0, "delayDays": 0, "offKm": 0})
	ship.voyages[0].status = "adrift"
	ship.voyages[0].etaMs = null
	_send(v, {"timeMs": NOW, "lights": []}, ship)
	v.step(Kit.DT)
	check(ring.call() > 0.9, "o anel diz que algo aconteceu")
	var node = v.craft._nodes["craft-0"].craft
	eq(node.material_override.get_shader_parameter("engine"), 0.0, "à deriva não há chama")
	v.host.quiet = true
	v.step(Kit.DT)
	eq(ring.call(), 0.0, "sem clarão nas Opções, sem anel")
	await _drop(v)


func test_the_way_is_the_one_of_the_engine() -> void:
	var c := {"accel": 1.0, "top": 0.999, "total": 12.0, "measured": true, "known": true, "status": "underway", "eta_ms": NOW, "read_ms": 0.0, "left": 12.0, "speed": 0.0}
	# 1 g até o meio de 12 anos-luz e a freada igual: (2/a)·√((1 + a·d/2)² − 1) anos
	var a := Voyage.LY_PER_YEAR2
	var whole := 2.0 / a * sqrt(pow(1.0 + a * 6.0, 2.0) - 1.0)
	near(Voyage.coming(c, whole), 12.0, 1e-6)
	near(Voyage.coming(c, whole / 2.0), 6.0, 1e-6)
	near(Voyage.coming(c, 0.0), 0.0, 1e-12)
	near(Voyage.coming(c, 0.001) / (a * 0.5e-6), 1.0, 1e-3, "no fim, ½·a·t²")
	eq(Voyage.engine(c, NOW - 1.0 * Voyage.YEAR_MS), 1, "freando")
	eq(Voyage.engine(c, NOW - (whole - 1.0) * Voyage.YEAR_MS), -1, "acelerando")


func near(got: float, want: float, slack: float, what := "") -> void:
	check(absf(got - want) <= slack, "%s: %.9f, esperado %.9f" % [what, got, want])


## A resposta gravada do servidor (vila pequena do menu, semente 692): entre uma leitura e outra a conta daqui é a do motor.
func test_the_recorded_voyages_are_read_and_stand_where_the_engine_says() -> void:
	var raw: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/admin_cosmos_voyages.json"))
	var read := Read.new()
	var all := Voyage.voyages(read, raw)
	eq(read.errors, [] as Array[String])
	eq(all.size(), raw.voyages.size(), "todas entram")
	for i in all.size():
		var left: float = raw.voyages[i].leftLy
		near(Voyage.left_at(all[i], raw.timeMs) / left, 1.0, 0.01, all[i].id)
		near(all[i].left / left, 1.0, 1e-4, "a posição dá a mesma distância")
		check(not Voyage.lines(all[i], raw.timeMs).is_empty() and Voyage.title(all[i]) != "")


func test_who_only_plays_never_asks_for_what_nobody_knows() -> void:
	var calls: Array = []
	var d = Kit.data([], calls)
	await d.open()
	await d.load_crafts()
	check(calls.has("/cosmos/voyages"), "pergunta o que se vê")
	check(not calls.any(func(c: String) -> bool: return c.begins_with("/admin")), "e nada além")
	d.oversee(true)
	eq(d.overseeing, false, "sem as ordens não há o que abrir")
	d.close()


## Revisão da #1181: a hora e a causa de uma chegada não saem na ficha do planeta, nem com o painel aberto (lá quem diz é o painel).
func test_the_planet_card_never_tells_of_an_arrival_to_come() -> void:
	var v = await Kit.view(tree)
	var home: String = v.data.universe.body
	var read := Read.new()
	v.data.events = read.events({"events": [
		{"id": "arrival-x", "kind": "arrival", "bodyId": home, "startMs": NOW + 7.2e7, "endMs": NOW + 7.2e7, "lat": null, "lon": null, "magnitude": 12.0, "data": {"warningMs": NOW - 1.0e6, "type": "supernova", "sourceId": "far_1"}},
		{"id": "rock-x", "kind": "impact", "bodyId": home, "startMs": NOW + 7.2e7, "endMs": NOW + 7.2e7, "lat": 0.0, "lon": 0.0, "magnitude": 1.0, "data": {"warningMs": NOW - 1.0e6}}]})
	eq(read.errors, [] as Array[String])
	Kit.put(v, Scale.PLANET)
	v.host.time_ms = NOW
	v.step(Kit.DT)
	v.choose({"kind": "body", "id": home})
	var text: String = v.hud.card.text()
	check(text.contains("Em 20 h"), "o que o céu avisa continua na ficha: " + text)
	check(not text.contains("viajantes") and not text.contains("a estrela explode"), "quem vem, não: " + text)
	v.data.events[0].start_ms = NOW - 3.6e6
	v.data.events[0].end_ms = NOW - 3.6e6
	v.choose({"kind": "body", "id": home})
	check(v.hud.card.text().contains("viajantes"), "depois da queda todos sabem: " + v.hud.card.text())
	await _drop(v)


## A conta das viagens inteiras é cara: com o painel fechado o servidor nunca é perguntado por ela.
func test_the_voyages_are_asked_only_with_the_panel_open() -> void:
	var calls: Array = []
	var d = Kit.data([], calls)
	await d.open()
	d.give = func(_p: String, _b: Dictionary) -> Dictionary: return {}
	var plain: Callable = d.fetch
	d.fetch = func(path: String) -> Dictionary:
		if path == "/cosmos/voyages":
			return {"status": 200, "body": {"timeMs": NOW, "lights": [], "underway": 1}}
		if path == "/admin/cosmos/voyages":
			calls.append(path)
			return {"status": 200, "body": Sample.voyages(NOW)}
		return await plain.call(path)
	var asked := func() -> int: return calls.count("/admin/cosmos/voyages")
	await d.load_crafts()
	await d.load_crafts()
	eq([asked.call(), d.underway, d.crafts.size()], [0, 1, 0], "fechado: sabe que há uma, e não pergunta qual")
	d.oversee(true)
	check(await wait_until(func() -> bool: return d.crafts.size() == 1), "aberto, ela vem")
	eq(asked.call(), 1)
	d.oversee(false)
	await d.load_crafts()
	eq([asked.call(), d.crafts.size()], [1, 0], "fechado de novo, para de perguntar")
	d.close()
