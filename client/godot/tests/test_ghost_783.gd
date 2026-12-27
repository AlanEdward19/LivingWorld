extends "res://tests/test_base.gd"
## #783: o fantasma no cliente: a figura só para quem o motor diz que o vê; quem só ouve não recebe figura; ao acabar, nada fica.

const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const GhostView := preload("res://Scenes/ghost_view.gd")
const Grid := preload("res://Scenes/grid.gd")
const S := preload("res://tests/test_street_life.gd")

const SAW := {"push": "ghost", "how": "saw", "text": "Um fantasma: Ana.", "npcId": 7, "body": 12, "x": 3, "y": 4, "floor": 1,
	"observable": {"name": "Ana", "sex": "Female", "ageYears": 40, "lifeStage": "Adult", "professionId": 0, "heightCm": 165, "growthFraction": 1.0},
	"appearance": {"skinTone": 40, "hairTone": 60, "hairCurl": 20, "build": 50}}


func _setup() -> Dictionary:
	var api := ApiClient.new(FakeTransport.new())
	api.player_token = "tok"
	api.open_player_channel()
	var view := GhostView.new()
	view.viewer = func() -> Vector3: return Vector3.ZERO
	api.ghost_seen.connect(view.receive)
	var told: Array = []
	view.noticed.connect(func(text: String, heard: bool): told.append([text, heard]))
	return {"api": api, "view": view, "told": told}


func test_who_sees_gets_a_translucent_figure_where_the_engine_says() -> void:
	var s := _setup()
	s.api.player_channel.push(SAW)
	var view: Object = s.view
	check(view.figure != null, "a figura existe")
	eq(view.figure.position, Grid.to_world(Vector2i(3, 4), Grid.floor_height()), "na célula e no andar do motor")
	eq([view.figure.display_name, s.told], ["Ana", [["Um fantasma: Ana.", false]]])
	var parts: Array = view.figure.find_children("*", "GeometryInstance3D", true, false)
	check(parts.size() > 0 and parts.all(func(p): return is_equal_approx(p.transparency, GhostView.VEIL)), "translúcido por inteiro")
	var before: int = view.get_child_count()
	s.api.player_channel.push(SAW)
	eq(view.get_child_count(), before, "a mesma aparição de novo não soma figura")
	view.level = func() -> int: return 0
	view._process(0.0)
	eq(view.figure.visible, false, "a casa mostra outro andar")
	view.free()


func test_who_only_hears_gets_no_figure_and_the_end_leaves_nothing() -> void:
	var s := _setup()
	var view: Object = s.view
	s.api.player_channel.push({"push": "ghost", "how": "heard", "text": "Passos e uma voz, e não há ninguém ali."})
	eq([view.figure, view.get_child_count(), view.is_processing()], [null, 0, false], "só ouve: nenhum nó")
	eq(s.told, [["Passos e uma voz, e não há ninguém ali.", true]])
	s.api.player_channel.push(SAW)
	s.api.player_channel.push({"push": "ghost", "how": "gone"})
	eq([view.figure, view.get_child_count(), view.is_processing()], [null, 0, false], "acabou a aparição")
	s.api.player_channel.push(SAW)
	s.api.close_player_channel()
	eq(view.figure, null, "sem canal não fica um fantasma parado")
	view.free()


func test_a_skip_of_time_silences_the_ghost_and_its_end_shows_who_is_still_there() -> void:
	var s := _setup()
	var view: Object = s.view
	var skip := [true]
	view.skipping = func() -> bool: return skip[0]
	var heard := {"push": "ghost", "how": "heard", "text": "Passos."}
	for i in 5: # a 8 h/s, uma aparição a cada 0,75 s
		s.api.player_channel.push(heard)
		s.api.player_channel.push({"push": "ghost", "how": "gone"})
		s.api.player_channel.push(SAW)
		view._process(0.0)
		eq([view.figure, s.told], [null, []], "no pulo, nem figura nem aviso")
		s.api.player_channel.push({"push": "ghost", "how": "gone"})
	skip[0] = false
	view._process(0.0)
	eq([view.figure, s.told, view.is_processing()], [null, [], false], "o que já se foi não volta depois do pulo")
	skip[0] = true
	s.api.player_channel.push(SAW)
	skip[0] = false
	view._process(0.0)
	check(view.figure != null and s.told.size() == 1, "acabou o pulo e ele ainda está lá")
	skip[0] = true
	view._process(0.0)
	eq([view.figure, s.told.size()], [null, 1], "o pulo começou com ele na tela")
	skip[0] = false
	s.api.player_channel.push({"push": "ghost", "how": "gone"})
	view._process(0.0)
	eq([view.figure, view.is_processing()], [null, false], "foi-se antes do primeiro quadro depois do pulo")
	view.free()


## A ligação do app de verdade: o corpo solto ou trocado não deixa o fantasma dele na tela, o andar é o que a casa mostra e o pulo é o do HUD.
func test_the_app_drops_the_ghost_with_the_body_and_follows_the_floor_and_the_skip() -> void:
	var app = await S.city_app(tree)
	var ghost = app.ghost
	var hud = app.player_hud
	app.api.ghost_seen.emit(SAW)
	check(ghost.figure != null, "o app mostra o que o canal diz")
	hud.switched.emit(12, 13)
	eq(ghost.figure, null, "trocou de corpo: o fantasma do outro some")
	app.api.ghost_seen.emit(SAW)
	hud.switched.emit(11, 12)
	check(ghost.figure != null, "o canal já tinha dito o que o corpo novo vê: fica")
	hud.released.emit()
	eq(ghost.figure, null, "soltou o corpo")

	app.api.ghost_seen.emit(SAW)
	ghost._process(0.0)
	eq([ghost.floor_level, ghost.figure.visible], [1, true], "sem a casa aberta, vê-se em qualquer andar")
	app.stage.active = true
	app.stage.interior_view.current_floor = 0
	ghost._process(0.0)
	eq(ghost.figure.visible, false, "a casa mostra o térreo: o do andar de cima não aparece")
	app.stage.interior_view.current_floor = 1
	ghost._process(0.0)
	eq(ghost.figure.visible, true, "subiu: aparece")
	app.stage.active = false

	app.feedback.played.clear()
	hud.time_view = {"skipping": true}
	ghost._process(0.0)
	eq(ghost.figure, null, "o pulo do HUD cala a figura")
	app.api.ghost_seen.emit({"how": "heard", "text": "Passos."})
	await tree.create_timer(0.1).timeout
	check(not app.feedback.played.has("step_wood"), "e o som")
	app.queue_free()
