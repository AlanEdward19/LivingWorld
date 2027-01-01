extends "res://tests/test_base.gd"
## #630: "Porta: Entrar" pelo E com o corpo parado na soleira. O motor responde com a pose já dentro (o prédio e a posição fina na porta);
## o HUD tem de pô-la no desenho na hora (sinal `placed` com o prédio, que abre a casa no app). Antes só a pose do andar (WASD) dizia o
## prédio: parada, a câmera ficava na fachada, com a porta preta e o telhado, até o jogador andar.

const PlayerHud := preload("res://Scenes/player_hud.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const HOUSE := 12
const DOOR := {"kind": "door", "id": HOUSE, "label": "", "verbs": ["enter"], "x": 5, "y": 4, "resources": []}


func _hud(inside_after: Dictionary) -> PlayerHud:
	var transport := FakeTransport.new()
	transport.on("POST /sessions", {"status": 200, "body": {"sessionToken": "tok", "playerId": "p-1"}})
	transport.channel_replier = func(command: Dictionary) -> Dictionary:
		var body: Variant = {"npcId": 7, "playerId": "p-1"}
		match String(command.command):
			"walk": body = {"playerId": "p-1", "npcId": 7, "x": 5, "y": 5, "buildingId": null, "floor": 0, "fx": 5.3, "fy": 5.7, "speedMps": 1.4, "cellMeters": 1.5}
			"reach": body = {"offers": [DOOR]}
			"interact": body = {"kind": command.kind, "id": command.id, "verb": command.verb, "quantity": 0, "value": 0, "outcome": null,
				"pose": inside_after.get(String(command.verb), {"playerId": "p-1", "npcId": 7, "x": 5, "y": 5, "buildingId": null, "floor": 0, "fx": 5.3, "fy": 5.7})}
		return {"seq": command.seq, "ok": true, "status": 200, "body": body}
	var hud := PlayerHud.new()
	hud.api = ApiClient.new(transport)
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	hud.session_enabled = true
	tree.root.add_child(hud)
	return hud


func test_entering_from_the_doorstep_places_the_body_inside_at_once() -> void:
	var inside := {"playerId": "p-1", "npcId": 7, "x": 5, "y": 4, "buildingId": HOUSE, "floor": 0, "readyInMs": 900, "fx": 5.5, "fy": 4.5,
		"speedMps": 1.4, "cellMeters": 1.5}
	var hud := _hud({"enter": inside})
	await hud.incarnate(7, "Helena")
	hud.sync_pose()
	check(await wait_until(func(): return hud.fine != Vector2.INF, 120), "a pose da soleira chegou")
	var placed: Array = []
	hud.placed.connect(func(building: int, floor_level: int): placed.append([building, floor_level]))
	await hud.interact(PlayerHud.menu_entries([DOOR])[0])
	eq(hud.building_id, HOUSE, "o corpo está no prédio que a resposta do Entrar diz, sem esperar o jogador andar")
	eq(placed, [[HOUSE, 0]], "o app é avisado uma vez (é o que abre a casa: telhado fora, cômodo e família)")
	check(await wait_until(func(): return hud.fine.distance_to(Vector2(5.5, 4.5)) < 0.05, 240),
		"o corpo parado converge para a posição fina do motor, na porta (não fica desenhado na soleira): %s" % hud.fine)
	hud.queue_free()


func test_an_answer_that_keeps_the_place_does_not_replace_the_pose() -> void:
	eq(PlayerHud.changes_place({"buildingId": null, "floor": 0}, -1, 0), false, "na rua e segue na rua")
	eq(PlayerHud.changes_place({"buildingId": HOUSE, "floor": 0}, HOUSE, 0), false, "dentro e segue no mesmo prédio e andar")
	eq(PlayerHud.changes_place({"buildingId": HOUSE, "floor": 1}, HOUSE, 0), true, "a escada muda o andar")
	eq(PlayerHud.changes_place({"buildingId": null, "floor": 0}, HOUSE, 0), true, "Sair põe o corpo na rua")
	eq(PlayerHud.changes_place({"x": 5, "y": 5}, HOUSE, 0), false, "sem a chave do prédio a resposta não diz onde o corpo está")


## #1243: quem sai de uma pessoa e entra em outra (de outra casa) recomeça do lugar que o motor diz: nada da posição de antes.
func test_entering_another_person_forgets_where_the_last_one_was() -> void:
	var hud := _hud({})
	await hud.incarnate(7, "Helena")
	hud.sync_pose()
	check(await wait_until(func(): return hud.fine != Vector2.INF, 120), "a pose da primeira pessoa chegou")
	hud._became(8, "Ivo")
	eq(hud.fine, Vector2.INF, "a posição era da pessoa anterior")
	hud.queue_free()
