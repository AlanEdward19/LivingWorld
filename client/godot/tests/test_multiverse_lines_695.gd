extends "res://tests/test_base.gd"
## #695: a árvore das linhas, a comparação de duas ("aqui fulano não morreu"), apagar uma linha e atravessar andando.

const App := preload("res://Scenes/app.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const LineTree := preload("res://Scenes/multiverse/line_tree.gd")
const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")
const Grid := preload("res://Scenes/grid.gd")
const DAY := 86400000
const CALENDAR := {"hours": 24, "days": 30, "months": 12}

var _universes: Array = []


func _line(id: String, parent: Variant, line_name: String, from_day: int, to_day: int, here: bool = false, holds: Array = []) -> Dictionary:
	return {"id": id, "parentId": parent, "kind": "branch" if parent != null else "foreign", "name": line_name, "divergeMs": from_day * DAY, "nowMs": to_day * DAY,
		"simulatedToMs": to_day * DAY, "isCurrent": here, "anchorKinds": holds}


func _family() -> Array:
	return [_line("mae", null, "Vila", 0, 400, false, ["root"]), _line("a", "mae", "Sem a febre", 60, 90, true, ["active"]), _line("b", "mae", "A outra", 80, 200),
		_line("a1", "a", "Neta", 70, 75)]


func _side(line_name: String, more: Dictionary) -> Dictionary:
	return {"name": line_name, "atMs": 90 * DAY, "population": 12, "births": 1, "deaths": 0, "wealth": 100, "cities": 1, "technologies": 3, "onlyHereCount": 0, "onlyHere": [],
		"firstDivergence": null}.merged(more, true)


func _diff() -> Dictionary:
	return {"a": "a", "b": "b", "sharedUntilMs": 60 * DAY, "sameInBoth": 10,
		"inA": _side("Sem a febre", {"onlyHereCount": 1, "onlyHere": [{"npcId": 5, "name": "Ana Prado", "ageYears": 32, "elsewhere": "dead"}]}),
		"inB": _side("A outra", {"deaths": 1, "firstDivergence": {"atMs": 82 * DAY, "kind": "Death", "label": "Um habitante faleceu", "participants": [5]}})}


func _open(preview: Dictionary = {}, player: bool = false, creator: bool = true) -> Array:
	_universes = _family()
	var world := Fx.snapshot(0, {"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")
	world.scope.kind = 0
	var transport := FakeTransport.new()
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 1.0, "atMs": 90 * DAY, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": world})
	transport.on("GET /multiverse/universes", func(_path): return {"status": 200, "body": _universes})
	transport.on("GET /multiverse/timeline", {"status": 200, "body": {"universeId": "a", "parentId": "mae", "name": "Sem a febre", "divergeMs": 60 * DAY, "nowMs": 90 * DAY,
		"simulatedToMs": 90 * DAY, "instants": [{"atMs": 0}, {"atMs": 60 * DAY}], "branches": [], "events": [], "facts": []}})
	transport.on("GET /multiverse/preview", {"status": 200, "body": {"universeId": "a", "atMs": 60 * DAY, "population": 12, "populationNow": 12, "goneCount": 0, "gone": [],
		"notBornCount": 0, "notBorn": [], "homeId": null, "passage": null, "full": null}.merged(preview, true)})
	transport.on("GET /multiverse/diff", {"status": 200, "body": _diff()})
	transport.on("DELETE /multiverse/universes/a1", func(_path):
		_universes = _universes.filter(func(u): return u.id != "a1")
		return {"status": 200, "body": {}})
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	app.clock_panel.can_control = creator
	if player:
		app.player_hud.is_active = true
		app.player_hud.player_id = "eu"
	check(await app.multiverse.open(), "a tela abre")
	var screen = app.multiverse.screen
	check(await wait_until(func(): return not screen.preview.is_empty()), "a prévia chega")
	return [app, screen, transport]


func test_the_tree_puts_each_child_under_its_mother() -> void:
	var shuffled := _family()
	shuffled.reverse()
	var rows := LineTree.ordered(shuffled)
	eq(rows.map(func(r): return [r.universe.id, r.depth, r.parent]), [["mae", 0, -1], ["b", 1, 0], ["a", 1, 0], ["a1", 2, 2]])
	eq(LineTree.ordered([_line("x", "sumida", "Órfã", 0, 1)]).size(), 1, "a filha de uma linha apagada não some da árvore")


func test_two_lines_say_who_did_not_die_here() -> void:
	var opened := await _open()
	var screen = opened[1]
	screen.show_tab(1)
	check(screen.lines.visible and not screen.time_box.visible, "a aba troca")
	eq(screen.lines.tree.current().id, "a", "abre na linha em que se está")
	screen.lines.tree.select(3)
	check(await wait_until(func(): return not screen.lines.diff.is_empty()), "a comparação chega")
	check("dia 1 do mês 3" in screen.lines.summary.text, screen.lines.summary.text)
	check("Aqui Ana Prado não morreu." in Kit.all_text(screen.lines.sides[0]), Kit.all_text(screen.lines.sides[0]))
	var there := Kit.all_text(screen.lines.sides[1])
	check("1 pessoa morreu" in there and "um habitante faleceu, dia 23 do mês 3" in there, there)
	opened[0].queue_free()


func test_who_only_plays_sees_only_people_they_know() -> void:
	var opened := await _open({}, true, false)
	var screen = opened[1]
	screen.show_tab(1)
	screen.lines.tree.select(3)
	check(await wait_until(func(): return not screen.lines.diff.is_empty()), "a comparação chega")
	eq(opened[2].count_calls("GET /multiverse/diff?a=a&b=b&limit=40&playerId=eu"), 1, "pergunta como quem joga, para o servidor marcar quem é conhecido")
	check(screen.go_button.disabled and "não achou o corpo" in Kit.all_text(screen.passage_box), "sem corpo no mundo, a passagem diz por que não abre")
	var here := Kit.all_text(screen.lines.sides[0])
	var there := Kit.all_text(screen.lines.sides[1])
	check(not "Ana" in here and "Nada de diferente com quem você conhece" in here, here)
	check(not "morreu" in there and not "faleceu" in there, "nem a morte de um estranho: %s" % there)
	_universes[3] = _line("a1", "a", "Neta", 70, 75, false, ["pinned"])
	check(await screen.data.load_all(), "relê as linhas")
	screen.lines.refresh()
	screen.lines.tree.select(2)
	check(not screen.lines.delete_button.visible, "quem só joga não apaga linha, nem a marcada para ficar")
	opened[0].queue_free()


func test_a_known_person_is_named_to_who_only_plays() -> void:
	var here := _side("x", {"onlyHere": [{"name": "Ana", "elsewhere": "dead", "known": true}, {"name": "Rui", "elsewhere": "dead", "known": false}], "wealth": 200, "technologies": 4})
	eq(Words.differences(here, _side("y", {"deaths": 2}), false), ["Aqui Ana não morreu.", "Conhecem 4 técnicas."] as Array[String])


func test_any_two_lines_can_be_compared() -> void:
	var opened := await _open()
	var screen = opened[1]
	screen.show_tab(1)
	screen.lines.tree.select(0)
	screen.lines.pin_button.pressed.emit()
	screen.lines.tree.select(3)
	check(await wait_until(func(): return opened[2].count_calls("GET /multiverse/diff?a=mae&b=b") == 1), "a fixada contra a escolhida")
	opened[0].queue_free()


func test_differences_speak_plainly() -> void:
	var here := _side("x", {"onlyHere": [{"name": "Ana", "elsewhere": "dead"}, {"name": "Rui", "elsewhere": "dead"}, {"name": "Bia", "elsewhere": "neverBorn"}, {"name": "Eva", "elsewhere": "away"}],
		"wealth": 200, "technologies": 4})
	eq(Words.differences(here, _side("y", {"deaths": 2})), ["Aqui Ana e Rui não morreram.", "Só aqui nasceu Bia.", "Eva está aqui, e não na outra.", "Desde a separação ninguém morreu.",
		"Conhecem 4 técnicas.", "São mais ricos aqui."] as Array[String])
	check(Words.differences(_side("x", {}), _side("y", {})).is_empty(), "iguais: nada a dizer")
	check("nada mudou" in Words.shared({"sharedUntilMs": 0, "sameInBoth": 12, "inA": _side("x", {}), "inB": _side("y", {})}, CALENDAR), "e a tela diz isso")
	var rich := {"sharedUntilMs": 0, "sameInBoth": 12, "inA": _side("x", {"wealth": 200}), "inB": _side("y", {})}
	check(not "nada mudou" in Words.shared(rich, CALENDAR), "só o dinheiro mudou: já não são iguais")
	check("origens diferentes" in Words.shared({"sharedUntilMs": null}, CALENDAR), "mundos sem raiz comum")


func test_a_line_is_deleted_only_after_the_question_and_never_one_that_is_held() -> void:
	var opened := await _open()
	var screen = opened[1]
	screen.show_tab(1)
	screen.lines.tree.select(0)
	check(screen.lines.delete_button.disabled and "todas saíram" in screen.lines.delete_button.tooltip_text, "a primeira linha não se apaga daqui, e diz por quê")
	screen.lines.tree.select(1)
	check(screen.lines.delete_button.disabled, "nem a linha em que se está")
	screen.lines.tree.select(2)
	screen.lines.delete_button.pressed.emit()
	eq(opened[2].count_calls("DELETE /multiverse/universes/a1"), 0, "nada se perde sem o sim")
	check("não há como desfazer" in Kit.all_text(screen.confirm_panel), "e a pergunta avisa")
	screen.confirm_yes.pressed.emit()
	check(await wait_until(func(): return screen.lines.tree.rows.size() == 3), "a árvore se refaz sem ela")
	check(not screen.confirm_panel.visible, "a pergunta fecha")
	opened[0].queue_free()


## #62: a linha que o console abriu nasce marcada para ficar. A limpeza não a leva; quem criou o mundo pode.
func test_a_line_marked_to_stay_is_deleted_by_who_made_the_world() -> void:
	var opened := await _open()
	var screen = opened[1]
	_universes[2] = _line("b", "mae", "A outra", 80, 200, false, ["pinned"])
	_universes[3] = _line("a1", "a", "Neta", 70, 75, false, ["traveler", "pinned"])
	opened[2].on("DELETE /multiverse/universes/b?pinned=true", func(_path):
		_universes = _universes.filter(func(u): return u.id != "b")
		return {"status": 200, "body": {}})
	check(await screen.data.load_all(), "relê as linhas")
	screen.lines.refresh()
	screen.show_tab(1)
	var row := func(id: String) -> int: return screen.lines.tree.rows.find_custom(func(r): return r.universe.id == id)
	screen.lines.tree.select(row.call("a1"))
	check(screen.lines.delete_button.disabled and "viajante" in screen.lines.delete_button.tooltip_text, "com alguém dentro, a marca não é o que segura")
	screen.lines.tree.select(row.call("b"))
	check(not screen.lines.delete_button.disabled, "só marcada: dá para apagar")
	screen.lines.delete_button.pressed.emit()
	check("marcada para ficar" in Kit.all_text(screen.confirm_panel), "a pergunta diz que ela é protegida")
	screen.confirm_yes.pressed.emit()
	check(await wait_until(func(): return screen.lines.tree.rows.size() == 3), "a linha some da árvore")
	eq(opened[2].count_calls("DELETE /multiverse/universes/b?pinned=true"), 1)
	opened[0].queue_free()


func test_going_to_another_line_asks_first_and_names_it() -> void:
	var opened := await _open()
	var screen = opened[1]
	screen.show_tab(1)
	screen.lines.tree.select(3)
	var asked: Array = []
	screen.travel_asked.disconnect(opened[0].multiverse.travel)
	screen.travel_asked.connect(func(trip): asked.append(trip))
	screen.lines.enter_button.pressed.emit()
	check(await wait_until(func(): return screen.confirm_panel.visible), "pergunta")
	check("Ir para A outra?" in Kit.all_text(screen.confirm_panel), Kit.all_text(screen.confirm_panel))
	check(screen.confirm_walk == null, "quem só assiste não tem corpo para ir andando")
	screen.confirm_yes.pressed.emit()
	eq([asked[0].kind, asked[0].universeId], ["enter", "b"])
	opened[0].queue_free()


func test_a_line_that_ended_cannot_be_visited() -> void:
	var opened := await _open()
	var screen = opened[1]
	_universes[2]["ended"] = {"atMs": 100 * DAY, "population": 30, "refugees": 4}
	await screen.data.load_all()
	screen.lines.refresh()
	screen.show_tab(1)
	screen.lines.tree.select(0)
	check(not screen.lines.enter_button.disabled, "às outras se vai")
	screen.lines.tree.select(3)
	check(screen.lines.enter_button.disabled and "acabou" in screen.lines.enter_button.tooltip_text, "não se vai a um mundo que acabou, e o botão diz por quê")
	screen._ask_enter(screen.lines.tree.current())
	check(await wait_until(func(): return "acabou" in Kit.all_text(screen.confirm_panel)), "nem por outro botão: %s" % Kit.all_text(screen.confirm_panel))
	eq(opened[2].count_calls("POST /multiverse/enter"), 0)
	opened[0].queue_free()


func test_a_full_multiverse_is_said_before_the_confirmation() -> void:
	var opened := await _open({"full": "Multiverse.MaxUniverses: já há 16 universos guardados, o teto deste mundo. Apague um para abrir outro."})
	var screen = opened[1]
	check(screen.go_button.disabled, "não deixa pedir o que não cabe")
	check("Já há 16 universos guardados" in Kit.all_text(screen.passage_box), Kit.all_text(screen.passage_box))
	opened[0].queue_free()


func test_the_new_line_can_be_named() -> void:
	var opened := await _open({}, true)
	var screen = opened[1]
	var asked: Array = []
	screen.travel_asked.disconnect(opened[0].multiverse.travel)
	screen.travel_asked.connect(func(trip): asked.append(trip))
	screen.go_button.pressed.emit()
	screen.line_name.text = "  Sem a febre "
	screen.confirm_walk.pressed.emit()
	eq([asked[0].name, asked[0].onFoot], ["Sem a febre", true])
	opened[0].queue_free()


class FakeApp extends Node:
	var player_hud := {"is_active": true, "fine": Vector2.ZERO}
	var power_layer = null
	var actor := Node3D.new()

	func player_actor() -> Node3D:
		return actor


func test_the_door_takes_whoever_walks_in_and_closes_behind_who_leaves() -> void:
	var app := FakeApp.new()
	var door := PortalDoor.new()
	door.app = app
	door.at = Vector2(Grid.units(4.0), 0)
	var seen: Array = []
	door.entered.connect(func(): seen.append("entrou"))
	door.faded.connect(func(): seen.append("fechou"))
	tree.root.add_child(app)
	app.add_child(door)
	door.set_process(false)
	door._process(1.0)
	eq(seen, [], "longe dela nada acontece")
	app.player_hud.fine = Vector2(Grid.units(3.5), 0)
	door._process(0.1)
	eq(seen, ["entrou"])
	app.player_hud.fine = Vector2(Grid.units(40.0), 0)
	door._process(0.1)
	eq(seen, ["entrou", "fechou"])
	app.player_hud.fine = Vector2.INF
	app.actor.position = Vector3(2.5, 0, 3.5)
	eq(door.body_at(), Vector2(2.5, 3.5), "antes do primeiro passo vale o lugar do boneco")
	app.actor.free()
	app.queue_free()


func test_the_door_opens_where_the_body_can_reach() -> void:
	var body := PlayerBody.new()
	eq(PortalDoor.spot(Vector2.ZERO, Vector2(1, 0), body), Vector2(Grid.units(4.0), 0), "sem o chão do motor, à frente")
	body.ground = WallAhead.new()
	var there := PortalDoor.spot(Vector2(0.5, 0.5), Vector2(1, 0), body)
	check(there != Vector2.INF and there.x < 1.0, "com parede à frente, abre para o lado: %s" % there)
	body.ground.shut = true
	eq(PortalDoor.spot(Vector2(0.5, 0.5), Vector2(1, 0), body), Vector2.INF, "sem lugar nenhum, não abre")


class WallAhead:
	var shut := false
	var crowd_limit := 9

	func is_valid() -> bool:
		return true

	func can_step(_from: Vector2i, to: Vector2i) -> bool:
		return not shut and to.x < 1
