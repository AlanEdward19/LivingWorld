extends "res://tests/test_base.gd"
## #1369: o filme de abertura é dado do cenário: lê com tolerância, monta cada plano dos filmes do jogo sem erro, move peças e gente com o tempo, pula, e passa uma vez por mundo.

const Book := preload("res://Scenes/film/film_book.gd")
const FilmSet := preload("res://Scenes/film/film_set.gd")
const FilmStage := preload("res://Scenes/film/film_stage.gd")
const Wire := preload("res://Scenes/film/film_wire.gd")
const Fx := preload("res://tests/fixtures.gd")
const App := preload("res://Scenes/app.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const FILES := ["packs/filho-do-poente/pack.json", "periods/campina-do-poente.json", "packs/noite-do-raio/pack.json", "packs/noite-de-goteira/pack.json"]


func _json(path: String) -> Dictionary:
	return JSON.parse_string(FileAccess.get_file_as_string(ProjectSettings.globalize_path("res://").path_join("../../scenarios").path_join(path)))


func _films() -> Array:
	var out: Array = []
	for path in FILES:
		var doc := _json(path)
		var errors: Array[String] = []
		out.append_array(Book.parse((doc.get("blocks", doc) as Dictionary).get("Presentation"), errors))
		eq(errors, [] as Array[String], path)
	return out


func test_wrong_fields_become_the_default_and_never_break() -> void:
	var errors: Array[String] = []
	var films := Book.parse({"films": [{"shots": [{}]}, {"id": "a", "order": 2, "shots": [{"seconds": "x", "pieces": [{"at": 3, "shape": "nada"}, 7], "camera": 1}]}, {"id": "b", "order": 1, "shots": [{}]}]}, errors)
	eq(errors.size(), 1, "filme sem id")
	eq(films.map(func(f): return f.id), ["b", "a"], "na ordem do dado")
	eq(films[1].shots[0].seconds, 5.0)
	eq(films[1].shots[0].pieces.size(), 1)
	eq(films[1].shots[0].pieces[0].shape, "box")
	eq(Book.parse(null).size(), 0)


func test_each_hero_sees_only_the_own_origin() -> void:
	var seen := func(called: String, powers: Array) -> Array: return _films().filter(func(f): return Book.belongs(f, called, powers)).map(func(f): return f.id)
	eq(seen.call("Elias", ["corpo-de-outro-sol"]), ["o-fim-do-poente", "dezoito-anos-depois"])
	eq(seen.call("Alzira", []), ["dezoito-anos-depois"])
	eq(seen.call("Beto Alencar", ["pe-de-raio"]), ["a-noite-do-raio"])
	eq(seen.call("Breno Uéine", ["gancho-de-telhado"]), ["a-noite-de-goteira"])
	eq(seen.call("Leonardo Neves", ["jato-de-geada"]), [])
	check(Book.belongs(Book.parse({"films": [{"id": "a", "shots": [{}]}]})[0], "Inês", []), "sem dono, passa para todos")


func test_every_shot_of_the_game_builds_and_moves() -> void:
	var films := _films()
	eq(films.size(), 4)
	for film in films:
		check(Book.seconds_of(film) <= 90.0, "%s: abertura curta" % film.id)
		for shot in film.shots:
			var stage := FilmSet.new()
			tree.root.add_child(stage)
			stage.build(shot)
			stage.at(0.0)
			var before := stage.camera.global_transform
			stage.at(float(shot.seconds) * 0.9)
			check(not before.is_equal_approx(stage.camera.global_transform), "%s: a câmera anda" % film.id)
			stage.free()


func test_calm_has_no_white_flash() -> void:
	var stage := FilmSet.new()
	tree.root.add_child(stage)
	stage.calm = true
	stage.build(Book.parse({"films": [{"id": "a", "shots": [{"flash": 1.0}]}]})[0].shots[0])
	check(stage.flash(1.0) < 0.01)
	stage.calm = false
	check(stage.flash(1.05) > 0.3)
	stage.free()


func test_it_ends_when_skipped_and_plays_once_per_world() -> void:
	var film: Dictionary = Book.parse({"films": [{"id": "a", "shots": [{}, {}]}]})[0]
	var stage := FilmStage.new()
	tree.root.add_child(stage)
	var ended := [0]
	stage.ended.connect(func() -> void: ended[0] += 1)
	stage.play(film)
	eq(stage.index, 0)
	stage.time = 5.0
	stage._process(0.016)
	eq(stage.index, 1)
	stage.finish()
	stage.finish()
	eq(ended[0], 1)
	var world := "teste-%d" % Time.get_ticks_usec()
	eq(FilmStage.due([film], world).size(), 1)
	FilmStage.mark(world, "a")
	eq(FilmStage.due([film], world).size(), 0)
	var file := ConfigFile.new()
	file.load(FilmStage.SEEN)
	file.erase_section(world)
	file.save(FilmStage.SEEN)


func _lap() -> FilmSet:
	var stage := FilmSet.new()
	tree.root.add_child(stage)
	stage.build(Book.parse({"films": [{"id": "a", "shots": [{"people": [{"age": 0.8, "pose": "carried"}, {"age": 36, "sex": "Female", "dress": true, "pose": "cradle", "yaw": 30},
		{"age": 37, "pose": "beside", "at": [0.5, 0, 0.0], "yaw": -20}]}]}]})[0].shots[0])
	stage.at(1.0)
	return stage


func _who(stage: FilmSet, pose: String) -> Dictionary:
	return stage._people.filter(func(p: Dictionary) -> bool: return p.data.pose == pose)[0]


func test_the_child_rests_on_the_arm_with_both_hands_on_it() -> void:
	var stage := _lap()
	var child: Node3D = _who(stage, "carried").fig
	var rig = _who(stage, "cradle").fig.rig
	var inside: Transform3D = child.transform.affine_inverse() * (_who(stage, "cradle").fig as Node3D).transform
	for wrist in [rig.at[rig.HAND_L], rig.at[rig.HAND_R]]:
		var near: Vector3 = inside * wrist
		check(Vector2(near.x, near.z).length() < 0.22 and near.y < 0.05 and near.y > -0.55, "a mão na manta: %s" % near)
	var head: Vector3 = child.transform * Vector3(0, 0.1, 0)
	check(head.y > 1.0 and head.y < 1.35, "no peito, não flutuando: %s" % head)
	stage.free()


func test_who_holds_looks_at_the_child_and_who_is_near_touches_the_shoulder() -> void:
	var stage := _lap()
	var child: Node3D = _who(stage, "carried").fig
	for pose in ["cradle", "beside"]:
		var fig: Node3D = _who(stage, pose).fig
		var rig = fig.rig
		var way: Vector3 = (fig.transform.affine_inverse() * child.position - rig.at[rig.HEAD]).normalized()
		check((rig.turn[rig.HEAD] * Vector3.BACK).dot(way) > 0.6, "%s olha para a criança" % pose)
	var hers: Node3D = _who(stage, "cradle").fig
	var his: Node3D = _who(stage, "beside").fig
	var gap := INF
	for h in [his.rig.HAND_L, his.rig.HAND_R]:
		for a in [hers.rig.ARM_L, hers.rig.ARM_R]:
			gap = minf(gap, (his.transform * his.rig.at[h]).distance_to(hers.transform * hers.rig.at[a]))
	check(gap < 0.14, "a mão no ombro: %.2f m" % gap)
	stage.free()


func test_a_child_alone_sleeps_where_it_was_put() -> void:
	var stage := FilmSet.new()
	tree.root.add_child(stage)
	stage.build(Book.parse({"films": [{"id": "a", "shots": [{"people": [{"age": 0.8, "pose": "carried", "at": [4, 1, 0]}, {"pose": "cradle"}, {"pose": "beside", "at": [9, 0, 0]}]}]}]})[0].shots[0])
	stage.at(1.0)
	check(_who(stage, "carried").fig.position.distance_to(Vector3(4, 1, 0)) < 0.4)
	stage.free()


func test_an_adult_lies_whole_on_the_mattress() -> void:
	var stage := FilmSet.new()
	tree.root.add_child(stage)
	stage.build(Book.parse({"films": [{"id": "a", "shots": [{"people": [{"age": 24, "pose": "lie", "at": [0, 0.74, 0]}]}]}]})[0].shots[0])
	for t in [0.0, 1.0, 2.5]:
		stage.at(t)
		var rig = _who(stage, "lie").fig.rig
		for i in rig.JAW: # os ossos do corpo; os do rosto vão com a cabeça
			check(rig.at[i].y > 0.02 and rig.at[i].y < 0.24, "a junta %d fica a %.2f m do colchão" % [i, rig.at[i].y])
	stage.free()


func test_who_says_goodbye_leans_and_reaches_for_the_sleeping_child() -> void:
	var stage := FilmSet.new()
	tree.root.add_child(stage)
	stage.build(Book.parse({"films": [{"id": "a", "shots": [{"people": [{"age": 0.6, "pose": "carried", "at": [0, 1.2, 0.2]}, {"pose": "beside", "at": [-1, 0, 0.1], "yaw": 86}]}]}]})[0].shots[0])
	stage.at(1.0)
	var fig: Node3D = _who(stage, "beside").fig
	var head: Vector3 = fig.transform.affine_inverse() * (_who(stage, "carried").fig.transform * Vector3(0, 0.1, 0))
	var gap := minf(fig.rig.at[fig.rig.HAND_L].distance_to(head), fig.rig.at[fig.rig.HAND_R].distance_to(head))
	check(gap < 0.62, "a mão vai até ela: %.2f m" % gap)
	stage.free()


func test_the_line_breaks_in_two_near_a_full_stop_and_gives_time_to_read() -> void:
	var font := ThemeDB.fallback_font
	eq(FilmStage.lines("Uma frase curta.", font, 36, 1180.0), "Uma frase curta.")
	eq(FilmStage.lines("Na nave só cabia um. Nenhum dos dois hesitou, nem por um instante.", font, 36, 1180.0).split("\n")[0], "Na nave só cabia um.")
	eq(FilmStage.wait_of("x".repeat(160), 3.0), 0.0, "o plano curto de outro mundo não perde a frase")
	var english: Dictionary = _json("../client/godot/lang/en_US/worlds.json")
	for pack in [FILES[0], FILES[2], FILES[3]]:
		for pair in _json(pack).texts.en_US:
			english[pair[0]] = pair[1]
	for film in _films():
		for shot in film.shots:
			for said: String in [shot.text, english.get(shot.text, "")]:
				check(said != "", "sem tradução: %s" % shot.text)
				var two := FilmStage.lines(said, font, FilmStage.TEXT_SIZE, FilmStage.LINE_MAX)
				check(two.split("\n").size() <= 2 and FilmStage._widest(two, font, FilmStage.TEXT_SIZE) <= FilmStage.LINE_MAX, "duas linhas: %s" % said)
				var read: float = shot.seconds - FilmStage.wait_of(said, shot.seconds) - FilmStage.SOFT_S
				check(read >= said.length() / FilmStage.LETTERS_S, "%s: %.1f s para ler" % [said, read])


func _world() -> Dictionary:
	var env := Fx.snapshot(0, {"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")
	env.scope.kind = 0
	return env


## O dono viu a abertura travada com o mundo andando por baixo: no filme o mundo espera e o 3D da cidade fica parado e sem desenho; depois, tudo como antes.
func test_the_world_waits_behind_the_film_and_comes_back() -> void:
	var films := {"films": [{"id": "a", "shots": [{}]}]}
	for end in ["acaba", "pula", "trava", "some", "cai"]:
		var transport := FakeTransport.new()
		transport.on("GET /extraordinary/presentation", {"status": 200, "body": films})
		transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": _world()})
		transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 0, "tickDeltaMs": 3600000, "year": 0}})
		var app := App.new()
		tree.root.add_child(app)
		await app.start(transport, false)
		var view: Viewport = app.get_viewport()
		Wire.open(app, true)
		for frame in 30:
			if app.has_node("Film"):
				break
			await tree.process_frame
		var stage = app.get_node("Film")
		check(app.popup_hold.reasons.has("film"), "%s: o relógio espera" % end)
		check(view.disable_3d, "%s: a cidade não é desenhada" % end)
		check(not app.world_view.can_process() and stage.can_process(), "%s: nem atualizada, e o filme anda" % end)
		if end == "acaba":
			stage.time = 99.0
			stage._process(0.016)
		elif end == "pula":
			stage.finish()
		elif end == "trava": # erro num plano: o tempo do filme não anda mais
			stage.set_process(false)
			for _i in 20:
				app.get_node("FilmQuiet")._process(1.0)
		elif end == "some": # o filme caiu sem avisar que acabou
			stage.free()
			for _i in 20:
				app.get_node("FilmQuiet")._process(1.0)
		else: # o jogo sai (ou erra) no meio do filme
			app.remove_child(app.get_node("FilmQuiet"))
		await tree.process_frame
		check(not app.popup_hold.reasons.has("film"), "%s: o relógio volta a andar" % end)
		check(not view.disable_3d and app.world_view.can_process(), "%s: a cidade volta" % end)
		app.queue_free()
		await tree.process_frame
