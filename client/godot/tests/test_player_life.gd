extends "res://tests/test_base.gd"
## #63 (AD-366): a vida do personagem próprio no cliente: sair do mundo, voltar onde estava, o relatório do que mudou (quanto tempo,
## quem o deu por morto, quem chorou e casou de novo, quem já sabe), a pessoa possuída que retoma a vida, o espectador e a pausa.

const ActionMenu := preload("res://Scenes/action_menu.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const ReturnPanel := preload("res://Scenes/return_panel.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const App := preload("res://Scenes/app.gd")
const Fx := preload("res://tests/fixtures.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")

const REPORT := {"npcId": 7, "name": "Ana", "awayMs": 790 * 24 * 3600000, "daysAway": 790, "ageYears": 30,
	"declaredDeadDaysAfter": 40, "declaredDeadBy": "a comunidade de Vila Alta", "employed": false,
	"mourned": [{"id": 8, "name": "Marta", "tie": "cônjuge"}, {"id": 9, "name": "João", "tie": "amigo"}],
	"remarried": [{"id": 8, "name": "Marta", "tie": "Pedro"}],
	"know": [{"id": 8, "name": "Marta", "tie": "cônjuge"}],
	"stillUnaware": [{"id": 9, "name": "João", "tie": "amigo"}]}


func _hud(transport, validate: bool = true) -> Object:
	var api := ApiClient.new(transport)
	api.validate_shapes = validate
	var hud := PlayerHud.new()
	hud.api = api
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	return hud


func _own_transport() -> Object:
	var transport := FakeTransport.new()
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	transport.on("POST /players/p-1/logout", {"status": 200, "body": {"npcId": 7, "playerId": "p-1", "away": true, "dazed": false, "disappearedAtMs": 5 * 3600000}})
	return transport


func test_the_return_text_says_how_long_who_declared_him_dead_who_mourned_remarried_and_who_still_does_not_know() -> void:
	var text: Dictionary = ReturnPanel.text_for(REPORT, 365)
	var all := "\n".join(text.lines)

	eq(text.title, "Ana voltou")
	check("fora por 2 anos e 2 meses" in all, all)
	check("continua com 30 anos" in all, "o corpo não envelheceu")
	check("A comunidade de Vila Alta declarou sua morte 1 mês depois" in all, "quem deu você por morto e quando (#534: sem gênero)")
	check("Choraram por você: Marta (cônjuge), João (amigo)" in all, "quem chorou")
	check("Marta casou de novo, com Pedro" in all, "quem casou de novo")
	check("sem trabalho" in all, "o emprego")
	check("Já sabem que você voltou: Marta (cônjuge)" in all)
	check("Ainda acham que você sumiu ou morreu: João (amigo)" in all, "a crença: quem não o viu nem ouviu falar")


func test_the_return_text_leaves_out_what_the_engine_did_not_say() -> void:
	var text: Dictionary = ReturnPanel.text_for({"name": "Rui", "daysAway": 3, "ageYears": 22, "employed": true,
		"mourned": [], "remarried": [], "know": [], "stillUnaware": []}, 360)
	var all := "\n".join(text.lines)

	check("fora por 3 dias" in all, all)
	check(not "morto" in all and not "Choraram" in all and not "casou" in all, "sem o dado, a linha não aparece")
	check("Seu trabalho segue seu" in all)
	eq([ReturnPanel.duration_text(0), ReturnPanel.duration_text(1), ReturnPanel.duration_text(45), ReturnPanel.duration_text(360, 360)],
		["menos de um dia", "1 dia", "1 mês", "1 ano"])


func test_leaving_with_the_own_character_says_he_left_the_world_and_offers_to_come_back_where_he_was() -> void:
	var transport := _own_transport()
	var hud := _hud(transport)
	var asked: Array = []
	hud.return_requested.connect(func(id: int): asked.append(id))
	await hud.incarnate(7, "Ana")

	await hud.logout()

	eq(hud.is_active, false)
	check("saiu do mundo" in hud.status_text and "reaparece onde estava" in hud.status_text, hud.status_text)
	eq([hud.return_button.visible, hud.return_button.text], [true, "Voltar como Ana"])
	hud.return_button.pressed.emit()
	eq(asked, [7], "o botão pede a volta do mesmo corpo")
	hud.free()


func test_coming_back_opens_the_report_and_hides_the_return_button() -> void:
	var transport := _own_transport()
	var hud := _hud(transport)
	hud.frame = PlayerFrame.new()
	hud.days_per_year = 365
	var reports: Array = []
	hud.came_back.connect(func(report: Dictionary): reports.append(report))
	await hud.incarnate(7, "Ana")
	await hud.logout()
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1", "returned": REPORT}})

	var ok: bool = await hud.incarnate(7, "pessoa 7")

	eq(ok, true)
	eq([hud.npc_name, hud.return_button.visible, reports.size()], ["Ana", false, 1], "o nome vem do motor; o botão some")
	eq(hud.frame.return_panel.visible, true, "o painel da volta abre")
	check("2 anos" in hud.frame.return_panel.title_text + "\n".join(hud.frame.return_panel.lines))
	hud.frame.return_panel.close()
	eq(hud.frame.return_panel.visible, false, "Seguir fecha")
	hud.frame.free()
	hud.free()


func test_a_possessed_person_resumes_her_life_or_stays_dazed_when_the_player_leaves() -> void:
	eq(PlayerHud.logout_text("Rafa", {"away": false, "dazed": false, "disappearedAtMs": null}).contains("volta à rotina"), true)
	check("atordoado" in PlayerHud.logout_text("Rafa", {"away": false, "dazed": true, "disappearedAtMs": null}), "sem vontade, fica sem rumo")
	check("desapareceu do mundo" in PlayerHud.logout_text("Rafa", {"disappearedAtMs": 3 * 3600000}), "fora do subsistema, o sumiço de antes")


func test_the_pause_note_in_player_mode_says_who_paused() -> void:
	var hud := _hud(_own_transport())
	await hud.incarnate(7, "Ana")

	hud.set_paused(true, "Pausado por admin desde Dia 3: manutenção")

	eq(hud._pause.visible, true)
	check("Pausado por admin" in hud._pause.text and "Suas ações só andam quando o tempo voltar" in hud._pause.text, hud._pause.text)
	hud.set_paused(true)
	eq(hud._pause.text, PlayerHud.PAUSED_NOTE, "sem autor, o aviso de sempre")
	hud.free()


func _app_transport() -> Object:
	var transport := _own_transport()
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 5 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /npcs/7", Fx.npc_inspect([]))
	return transport


func test_spectator_mode_has_no_write_surface_and_says_it_sees_the_truth() -> void:
	var transport := _app_transport()
	var app := App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)
	var node := NpcActor.new()
	node.setup(7, Vector2i(1, 1), 0, app.labels)
	app.add_child(node)
	app.world_view.npc_nodes[7] = node

	eq(app.set_spectating(true), true)
	await app.incarnate(7)
	await app.open_creator()

	eq(transport.calls.filter(func(c: String) -> bool: return c.begins_with("POST /players/")), [], "nada vai a /players/*")
	eq([app.player_hud.is_active, app.spectator_banner.visible], [false, true])
	check("verdade" in app.spectator_banner.text, "a faixa diz que se vê a verdade")
	eq(ActionMenu.find(app.observer_menu.entries(), "spectate").on, true, "o menu mostra o modo ligado")

	app.set_spectating(false)
	await app.incarnate(7)
	eq(app.player_hud.is_active, true, "fora do modo espectador, encarna")
	eq(app.set_spectating(true), false, "com corpo, não passa a só assistir")
	app.queue_free()
