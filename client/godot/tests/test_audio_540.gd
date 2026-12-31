extends "res://tests/test_base.gd"
## #540: chuva que se ouve, sons de ambiente e música em arquivo (síntese e composição próprias, `tools/make_audio.gd`), com o que o
## motor e a cena dizem mandando no volume de cada um.

const O := preload("res://tests/observable_fixtures.gd")
const S := preload("res://tests/test_street_life.gd")
const W := preload("res://tests/test_weather.gd")
const Ambience := preload("res://Scenes/ambience.gd")
const Music := preload("res://Scenes/music.gd")
const Soundscape := preload("res://Scenes/soundscape.gd")
const Parse := preload("res://Store/observable_parse.gd")
const SkyLife := preload("res://Scenes/sky_life.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")

const PATH := "user://test_audio_540.cfg"
const LOOPS: Array[String] = ["wind", "rain", "rain_roof", "stream", "crickets", "murmur", "fire_roar", "fire_crackle"]
const CALLS: Array[String] = ["bird_1", "bird_2", "bird_3", "owl", "thunder_near", "thunder_far", "skyfall_near", "skyfall_far"]


static func _now(extra := {}) -> Dictionary:
	return Parse.weather(W.weather(extra))


func test_the_recorded_sounds_and_the_music_ship_with_the_game() -> void:
	for name_of in LOOPS + CALLS:
		var stream := Ambience.sound(name_of) as AudioStreamWAV
		check(stream != null, "%s existe em arquivo" % name_of)
		if stream == null:
			continue
		check(stream.get_length() >= 1.0 and stream.data.size() > 4000, "%s tem som de verdade: %.1f s" % [name_of, stream.get_length()])
		eq(stream.loop_mode, AudioStreamWAV.LOOP_FORWARD if name_of in LOOPS else AudioStreamWAV.LOOP_DISABLED, "%s em laço?" % name_of)
		if name_of in LOOPS:
			check(absf(float(stream.loop_end) / stream.mix_rate - stream.get_length()) < 0.05, "%s: o laço cobre o som inteiro" % name_of)
	check(Music.TRACKS.size() >= 1, "ao menos uma música")
	for track in Music.TRACKS:
		var stream := load(Music.FOLDER + track + ".res") as AudioStreamWAV
		check(stream != null and stream.get_length() >= 45.0 and stream.stereo, "%s é uma faixa inteira" % track)
	var presets := FileAccess.get_file_as_string("res://export_presets.cfg")
	check('export_filter="all_resources"' in presets and not "audio/" in presets, "o jogo exportado leva a pasta de som")


func test_rain_on_the_clock_is_heard() -> void:
	var app = await S.city_app(tree)
	var ambience = app.ambience
	app.stream.delta_applied.emit(O.delta({"climate": W.climate({"precipitation": "none", "storm": false})}))
	for i in 30:
		ambience._process(0.1)
	eq(ambience._loops.rain.playing, false, "sem chuva, a camada fica parada (sem custo)")
	app.stream.delta_applied.emit(O.delta({"climate": W.climate({"intensity": "light", "storm": false})}))
	check("chuva" in app.weather_label.text, "o relógio diz chuva: " + app.weather_label.text)
	for i in 30:
		ambience._process(0.1)
	check(ambience._loops.rain.playing and ambience._loops.rain.volume_db > -24.0, "e a chuva se ouve: %.1f dB" % ambience._loops.rain.volume_db)
	check(app.world_view.weather.rain.emitting, "a mesma chuva que se vê")
	ambience.set_muted(true)
	eq([ambience._loops.rain.playing, ambience.music.muted], [false, true], "M cala a chuva e a música")
	app.queue_free()


func test_each_layer_follows_what_the_engine_and_the_scene_say() -> void:
	var out: Dictionary = Ambience.OUTSIDE
	var dry := _now({"precipitation": "none", "storm": false, "temperatureNowC": 20.0, "windMs": 2.0})
	var wet := _now({"temperatureNowC": 20.0, "windMs": 2.0})
	var heavy: Dictionary = Ambience.mix(1.0, wet, out)
	check(heavy.rain > Ambience.mix(1.0, _now({"intensity": "light", "temperatureNowC": 20.0}), out).rain, "chuva forte soa mais que a fraca")
	check(heavy.birds < Ambience.mix(1.0, dry, out).birds * 0.4, "na chuva o pássaro se cala")
	eq(Ambience.mix(1.0, _now({"precipitation": "snow", "storm": false}), out).rain, 0.0, "neve não faz barulho de chuva")
	check(Ambience.mix(0.0, dry, out).crickets > 0.5 and Ambience.mix(0.0, _now({"precipitation": "none", "temperatureNowC": 1.0}), out).crickets == 0.0, "grilo só em noite quente")
	check(Ambience.mix(1.0, _now({"windMs": 15.0}), out).wind > Ambience.mix(1.0, _now({"windMs": 1.0}), out).wind, "vento do motor")
	var indoors: Dictionary = Ambience.mix(1.0, wet, {"indoors": true, "river": 1.0, "people": 12, "close": 1.0})
	check(indoors.rain_roof > 0.5 and indoors.rain < heavy.rain * 0.3, "dentro de casa a chuva bate no telhado")
	var bank: Dictionary = Ambience.mix(1.0, dry, {"indoors": false, "river": 1.0, "people": 12, "close": 1.0})
	check(bank.stream > 0.9 and bank.murmur > 0.9 and indoors.stream < bank.stream, "rio e gente por perto")
	eq([Ambience.mix(1.0, dry, out).stream, Ambience.mix(1.0, dry, out).murmur], [0.0, 0.0], "sem rio nem gente, nada deles")


func test_the_surroundings_are_read_from_the_cells_around_the_view() -> void:
	eq(Soundscape.river_level({Vector2i(5, 5): true}, Vector2i(5, 5)), 1.0, "na margem")
	check(Soundscape.river_level({Vector2i(5, 5): true}, Vector2i(10, 5)) < 0.8, "mais longe, mais baixo")
	eq(Soundscape.river_level({Vector2i(5, 5): true}, Vector2i(40, 5)), 0.0, "longe, nada")
	var app = await S.city_app(tree)
	var place: Dictionary = Soundscape.read(app)
	eq(place.indoors, false, "na rua")
	var ids: Array = app.world_view.npcs.nodes.keys()
	check(not ids.is_empty(), "há gente no fixture")
	var node = app.world_view.npcs.nodes[ids[0]]
	var members := {Vector2i(3, 3): [ids[0]]}
	var awake: int = node.action
	node.action = 2
	eq(Soundscape.crowd(members, app.world_view.npcs.nodes, Vector2i(4, 4)), 1, "quem está acordado por perto conta")
	node.action = Soundscape.SLEEP
	eq(Soundscape.crowd(members, app.world_view.npcs.nodes, Vector2i(4, 4)), 0, "quem dorme não conversa")
	node.action = awake
	app.queue_free()


func test_music_picks_the_track_of_the_world_plays_and_rests() -> void:
	eq([Music.pick(false, false), Music.pick(true, false), Music.pick(true, true)], ["music_day", "music_night", "music_rain"], "dia, noite, chuva")
	var music := Music.new()
	tree.root.add_child(music)
	eq(music._player.bus, StringName(Music.BUS), "no barramento da música")
	music.night = true
	music._wait = 0.01
	check(await wait_until(func(): return music.track != ""), "a faixa entra depois da espera")
	eq([music.track, music._player.playing], ["music_night", true], "a da noite")
	music.set_muted(true)
	eq(music._player.stream_paused, true, "M pausa a faixa")
	music.set_muted(false)
	eq(music._player.stream_paused, false, "e ela segue de onde parou")
	music.night = false
	music._process(0.1)
	eq(music.track, "music_night", "o dia nascer não corta a música no meio")
	music._player.finished.emit()
	eq(music.track, "", "acabou: silêncio")
	check(music._wait >= Music.PAUSE_MIN, "e o silêncio dura: %s s" % music._wait)
	music.queue_free()


func test_the_music_volume_in_options_is_kept_and_applied() -> void:
	DirAccess.remove_absolute(PATH)
	var settings = GameSettings.load_from(PATH)
	var screen = preload("res://Scenes/menu/options_screen.gd").new()
	screen.settings = settings
	tree.root.add_child(screen)
	screen.music_slider.value = 30
	eq(screen.music_label.text, "30%", "o rótulo acompanha")
	eq(GameSettings.load_from(PATH).music_volume, 0.3, "guardado")
	var bus := AudioServer.get_bus_index(Music.BUS)
	check(absf(db_to_linear(AudioServer.get_bus_volume_db(bus)) - 0.3) < 0.01, "aplicado no barramento")
	screen.music_slider.value = 0
	check(AudioServer.is_bus_mute(bus), "zero cala a música sem calar o ambiente")
	check(not AudioServer.is_bus_mute(AudioServer.get_bus_index("Master")), "o resto segue")
	settings.music_volume = 0.6
	settings.apply(tree)
	screen.free()
	DirAccess.remove_absolute(PATH)


func test_lightning_only_in_the_storm_of_the_engine_and_thunder_comes_after() -> void:
	var app = await S.city_app(tree)
	var sky: SkyLife = app.sky_life
	sky.paused = false
	var flashes: Array = []
	sky.struck.connect(func(far: float): flashes.append(far))
	app.stream.delta_applied.emit(O.delta({"climate": W.climate({"storm": false})}))
	for i in 400:
		sky.advance(0.1)
	eq(flashes.size(), 0, "chuva sem tempestade: sem raio")
	app.stream.delta_applied.emit(O.delta({"climate": W.climate()}))
	var base: float = app._environment.ambient_light_energy
	var brightest := 0.0
	for i in 2000: # 100 s
		sky.advance(0.05)
		brightest = maxf(brightest, app._environment.ambient_light_energy)
	check(flashes.size() >= 2 and flashes.size() <= 100.0 / SkyLife.STORM_MIN + 1.0, "raios sem estrobo: %d em 100 s" % flashes.size())
	check(brightest > base + 0.2, "o clarão ilumina a cena: %.2f > %.2f" % [brightest, base])
	for i in 20:
		sky.storm = false
		sky.advance(0.1)
	check(absf(app._environment.ambient_light_energy - base) < 0.001, "e a luz volta")
	sky._flash_age = 0.0
	sky.advance(0.08)
	check(app._environment.ambient_light_energy > base + 0.1, "outro clarão aceso")
	sky.paused = true
	for i in 20:
		sky.advance(0.1)
	check(absf(app._environment.ambient_light_energy - base) < 0.001, "pausar no meio do clarão não deixa a tela clara")
	sky.paused = false
	app.ambience.set_muted(false)
	app.ambience.thunder(0.0)
	app.ambience._process(0.1)
	eq(app.ambience._thunder.playing, false, "o trovão não chega junto com a luz")
	app.ambience._process(0.5)
	eq(app.ambience._thunder.playing, true, "chega depois")
	app.ambience.set_muted(true)
	app.ambience.thunder(0.5) # raio com o som desligado
	app.ambience.set_muted(false)
	for i in 50:
		app.ambience._process(0.1)
	eq(app.ambience._thunder.playing, false, "ligar o som depois não traz um trovão atrasado")
	app.queue_free()


func test_leaving_the_game_silences_everything_before_the_program_ends() -> void:
	var app = await S.city_app(tree)
	app.ambience.set_weather({"precipitation": "rain", "intensity": "heavy"})
	for _i in 5:
		app.ambience._process(0.5)
	check(app.ambience._loops["rain"].playing, "a chuva tocava")
	await app.release_observation()
	var playing: Array = app.ambience.find_children("*", "AudioStreamPlayer", true, false).filter(func(voice): return voice.playing)
	eq(playing.size(), 0, "nenhum som segue tocando depois de sair")
	app.queue_free()
