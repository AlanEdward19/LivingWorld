extends "res://tests/test_base.gd"
## #783: o fantasma no cliente: a figura só para quem o motor diz que o vê; quem só ouve não recebe figura; ao acabar, nada fica.

const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const GhostView := preload("res://Scenes/ghost_view.gd")
const Grid := preload("res://Scenes/grid.gd")

const SAW := {"push": "ghost", "how": "saw", "text": "Um fantasma: Ana.", "npcId": 7, "x": 3, "y": 4, "floor": 1,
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
