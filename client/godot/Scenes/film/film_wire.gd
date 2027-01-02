extends RefCounted
## #1369: passa os filmes do cenário (`Presentation.films`) na primeira vez que se entra no mundo, um atrás do outro, e os guarda como vistos. Sem filme, com o servidor
## antigo ou com o mundo já visto, nada nasce. «Menos clarão» e «sem tremor» das opções valem aqui também.

const Book := preload("res://Scenes/film/film_book.gd")
const FilmQuiet := preload("res://Scenes/film/film_quiet.gd")
const FilmStage := preload("res://Scenes/film/film_stage.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")


## Volta quando o último filme acaba ou é pulado. `again`: mesmo os já vistos.
static func open(app, again := false) -> void:
	var response: Dictionary = await app.api.power_presentation()
	if not response.ok:
		return
	var errors: Array[String] = []
	var films := Book.parse(response.body, errors)
	for line in errors:
		push_warning("Presentation: " + line)
	if films.is_empty():
		return
	var info: Dictionary = await app.api.world_info()
	var world := String(info.body.get("worldId", "")) if info.ok else ""
	var catalog = Presentation.parse(response.body)
	films = await _mine(app, films)
	var due: Array = films if again else FilmStage.due(films, world)
	if due.is_empty() or not is_instance_valid(app) or not app.is_inside_tree():
		return
	var quiet := FilmQuiet.new(app) # um só para a fila: entre dois filmes o mundo não anda nem aparece
	app.add_child(quiet)
	if app.popup_hold != null and app.player_hud != null:
		await app.player_hud._ensure_session() # a espera vai pelo canal do jogador; quem só olha ainda não o tem
	for film in due:
		if not is_instance_valid(app) or not app.is_inside_tree():
			return
		var stage := FilmStage.new()
		stage.calm = app.settings != null and (app.settings.reduce_flash or not app.settings.shake)
		stage.effect = func(id: String, from: Vector3, to: Vector3, where: Node3D) -> void: _effect(catalog, stage.calm, id, from, to, where)
		app.add_child(stage)
		stage.play(film)
		if not stage._over: # um filme vazio acaba na hora
			await stage.ended
		FilmStage.mark(world, film.id)
	if not is_instance_valid(quiet):
		return
	quiet.free()
	if app.clock_panel != null:
		await app.clock_panel.refresh() # o relógio da tela não extrapola o tempo do filme


## #1505: num mundo de vários heróis, só os filmes de quem se joga: os que pedem um poder ou um nome esperam por essa pessoa.
static func _mine(app, films: Array) -> Array:
	if films.all(func(one: Dictionary) -> bool: return Book.belongs(one, "", [])):
		return films
	var held: Array = []
	var me: String = app._viewer_id()
	if me != "":
		var response: Dictionary = await app.api.player_powers(me)
		if response.ok:
			held = response.body.get("powers", []).map(func(one: Dictionary) -> String: return String(one.get("id", "")))
	var called := String(app.store.names.get(app.player_hud.npc_id if me != "" else app.selected_npc, ""))
	return films.filter(func(one: Dictionary) -> bool: return Book.belongs(one, called, held))


## O mesmo efeito do poder no jogo, desenhado no cenário do plano.
static func _effect(catalog, calm: bool, id: String, from: Vector3, to: Vector3, where: Node3D) -> void:
	var layer: Node3D = where.get_node_or_null("Effects")
	if layer == null:
		layer = PowerLayer.new()
		layer.name = "Effects"
		layer.catalog = catalog
		layer.calm_of = func() -> bool: return calm
		layer.eye = func() -> Vector3: return where.camera.global_position
		where.add_child(layer)
	layer.play(id, {"from": from, "to": to})
