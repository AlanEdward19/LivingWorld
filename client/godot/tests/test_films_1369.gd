extends "res://tests/test_base.gd"
## #1369: o filme de abertura é dado do cenário: lê com tolerância, monta cada plano dos filmes do jogo sem erro, move peças e gente com o tempo, pula, e passa uma vez por mundo.

const Book := preload("res://Scenes/film/film_book.gd")
const FilmSet := preload("res://Scenes/film/film_set.gd")
const FilmStage := preload("res://Scenes/film/film_stage.gd")
const FILES := ["packs/filho-do-poente/pack.json", "periods/campina-do-poente.json"]


func _films() -> Array:
	var out: Array = []
	for path in FILES:
		var doc: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(ProjectSettings.globalize_path("res://").path_join("../../scenarios").path_join(path)))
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


func test_every_shot_of_the_game_builds_and_moves() -> void:
	var films := _films()
	eq(films.size(), 2)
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
